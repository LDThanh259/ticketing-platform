using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Infrastructure.RabbitMq.Messages;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;

namespace Ticketing.Notification.Workers;

/// <summary>
/// Worker lắng nghe queue notification.generic-request trên RabbitMQ.
/// Các module khác publish <see cref="GenericNotificationRequest"/> vào queue này
/// để yêu cầu tạo thông báo. Nếu RabbitMQ chưa cấu hình, worker tự tắt (graceful).
///
/// <para><b>Retry có giới hạn.</b> Lỗi payload/permanent vào DLQ ngay; lỗi còn lại retry
/// sau 30 giây, 2 phút và 10 phút rồi mới vào DLQ. Message chỉ ACK sau khi publish đích
/// được broker xác nhận.</para>
///
/// <para><b>Chống gửi trùng.</b> Redelivery sau sự cố (hoặc khi producer publish lại cùng
/// messageId) sẽ tạo thông báo thứ hai nếu không có khoá. Worker gắn mỗi request với
/// messageId của broker làm <c>dedupKey</c>, nên lần xử lý lại gặp lại đúng thông báo cũ và
/// chỉ gửi lại kênh chưa thành công.</para>
/// </summary>
public sealed class GenericNotificationWorker : BackgroundService
{
    private const string RetryAttemptHeader = "x-ticketing-retry-attempt";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<GenericNotificationWorker> _logger;

    public GenericNotificationWorker(
        IRabbitMqConnectionFactory connectionFactory,
        IServiceProvider serviceProvider,
        ILogger<GenericNotificationWorker> logger)
    {
        _connectionFactory = connectionFactory;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_connectionFactory.Enabled) return;
        var attempt = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var stage = "connection";
            try
            {
                var connection = await _connectionFactory.GetConnectionAsync(stoppingToken);
                if (connection is null)
                    throw new IOException("RabbitMQ is disabled or unavailable.");
                stage = "channel";
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(
                        publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true),
                    stoppingToken);

                var closed = new TaskCompletionSource<ShutdownEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, reason) => { closed.TrySetResult(reason); return Task.CompletedTask; };

                stage = "topology";
                await DeclareQueuesAsync(channel, stoppingToken);
                stage = "consume";

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, ea) =>
                    await HandleMessageAsync(channel, ea, stoppingToken);

                await channel.BasicConsumeAsync(
                    queue: NotificationQueues.GenericRequest,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation("Generic Notification Worker started on queue {Queue}", NotificationQueues.GenericRequest);

                attempt = 0;
                // Automatic recovery handles connection loss. A channel exception needs a
                // fresh channel/consumer; topology/configuration errors are fatal below.
                var reason = channel.CloseReason ?? await closed.Task.WaitAsync(stoppingToken);
                if (reason.ReplyCode is 403 or 404 or 405 or 406 or 530)
                    throw new InvalidOperationException($"RabbitMQ channel configuration failure ({reason.ReplyCode}).");
                throw new IOException($"RabbitMQ channel closed ({reason.ReplyCode}).");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) when (!RabbitMqFailure.IsPermanent(ex))
            {
                var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(attempt++, 5))));
                _logger.LogWarning("Notification worker RabbitMQ {Stage} failed ({ErrorType}); retrying in {DelaySeconds}s.",
                    stage, ex.GetType().Name, delay.TotalSeconds);
                try { await Task.Delay(delay, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Notification worker RabbitMQ {Stage} has a permanent configuration error.", stage);
                throw;
            }
        }
    }

    /// <summary>
    /// Khai báo queue chính không kèm arguments để tương thích queue đã tồn tại.
    /// Message lỗi được publish có confirm rõ ràng sang DLQ.
    /// </summary>
    private async Task DeclareQueuesAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await NotificationQueues.DeclareGenericRequestQueuesAsync(channel, cancellationToken);

        _logger.LogInformation(
            "Dead-letter queue {DeadLetter} declared for {Queue}.",
            NotificationQueues.GenericRequestDeadLetter, NotificationQueues.GenericRequest);
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetString(ea.Body.ToArray());

        try
        {
            var request = JsonSerializer.Deserialize<GenericNotificationRequest>(body, JsonOptions);
            if (request == null)
            {
                // Body không đọc được là lỗi producer vĩnh viễn — redelivery sẽ hỏng y hệt.
                _logger.LogError(
                    "Received an unparsable generic notification body; routing to DLQ {Queue}.",
                    NotificationQueues.GenericRequestDeadLetter);
                await DeadLetterAsync(channel, ea, cancellationToken);
                return;
            }

            if (request.TargetUserId == Guid.Empty
                || string.IsNullOrWhiteSpace(request.TemplateCode)
                || request.Data is null
                || (request.NotificationType is { } type && !Enum.IsDefined((NotificationType)type)))
            {
                _logger.LogError(
                    "Received an invalid generic notification request; routing to DLQ {Queue}.",
                    NotificationQueues.GenericRequestDeadLetter);
                await DeadLetterAsync(channel, ea, cancellationToken);
                return;
            }

            using var scope = _serviceProvider.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

            await notificationService.CreateNotificationAsync(
                request.TargetUserId,
                request.TemplateCode,
                request.Data,
                (NotificationType)(request.NotificationType ?? (int)NotificationType.System),
                actionCode: request.ActionCode,
                payload: request.Payload,
                dedupKey: BuildDedupKey(ea),
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "Processed generic notification request. User: {UserId}, Template: {Template}",
                request.TargetUserId, request.TemplateCode);

            await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
        }
        catch (NotificationSuppressedException ex)
        {
            _logger.LogInformation(
                "Acknowledging suppressed notification request for template {TemplateCode}.",
                ex.NotificationKey);
            await channel.BasicAckAsync(ea.DeliveryTag, false, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown is not a delivery failure. Leave the message available for another worker.
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: true, CancellationToken.None);
        }
        catch (Exception ex) when (IsPermanent(ex))
        {
            _logger.LogError(ex,
                "Permanent failure processing generic notification request; routing to DLQ {Queue}.",
                NotificationQueues.GenericRequestDeadLetter);
            await DeadLetterAsync(channel, ea, cancellationToken);
        }
        catch (Exception ex)
        {
            var retryAttempt = GetRetryAttempt(ea.BasicProperties?.Headers) + 1;
            var retryQueue = NotificationQueues.GetGenericRequestRetryQueue(retryAttempt);
            if (retryQueue is null)
            {
                _logger.LogError(ex,
                    "Generic notification request failed after all retries; routing to DLQ {Queue}.",
                    NotificationQueues.GenericRequestDeadLetter);
                await DeadLetterAsync(channel, ea, cancellationToken);
                return;
            }

            _logger.LogWarning(ex,
                "Generic notification request failed; scheduling retry {Attempt} in queue {Queue}.",
                retryAttempt, retryQueue);
            await RetryAsync(channel, ea, retryQueue, retryAttempt, cancellationToken);
        }
    }

    private static bool IsPermanent(Exception exception) =>
        exception is JsonException
        || exception is OutboxPermanentException
        || exception is IOutboxFailureClassification { IsPermanent: true };

    private static int GetRetryAttempt(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue(RetryAttemptHeader, out var value))
            return 0;

        return value switch
        {
            byte number => number,
            short number => number,
            int number => Math.Max(0, number),
            long number => (int)Math.Clamp(number, 0, int.MaxValue),
            ulong number => (int)Math.Min(number, int.MaxValue),
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var number) => Math.Max(0, number),
            _ => 0
        };
    }

    private async Task RetryAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        string retryQueue,
        int retryAttempt,
        CancellationToken cancellationToken)
    {
        try
        {
            var headers = ea.BasicProperties.Headers is null
                ? new Dictionary<string, object?>()
                : new Dictionary<string, object?>(ea.BasicProperties.Headers);
            headers[RetryAttemptHeader] = retryAttempt;
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = ea.BasicProperties.ContentType,
                MessageId = ea.BasicProperties.MessageId,
                Timestamp = ea.BasicProperties.Timestamp,
                CorrelationId = ea.BasicProperties.CorrelationId,
                Headers = headers
            };

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: retryQueue,
                mandatory: true,
                basicProperties: properties,
                body: ea.Body,
                cancellationToken: cancellationToken);
            await channel.BasicAckAsync(ea.DeliveryTag, false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Could not confirm retry publish to {Queue}; requeueing original message.", retryQueue);
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: true, CancellationToken.None);
        }
    }

    private async Task DeadLetterAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        CancellationToken cancellationToken)
    {
        try
        {
            var headers = ea.BasicProperties.Headers is null
                ? null
                : new Dictionary<string, object?>(ea.BasicProperties.Headers);
            // A DLQ replay starts a fresh retry budget.
            headers?.Remove(RetryAttemptHeader);

            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = ea.BasicProperties.ContentType,
                MessageId = ea.BasicProperties.MessageId,
                Timestamp = ea.BasicProperties.Timestamp,
                CorrelationId = ea.BasicProperties.CorrelationId,
                Headers = headers
            };
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: NotificationQueues.GenericRequestDeadLetter,
                mandatory: true,
                basicProperties: properties,
                body: ea.Body,
                cancellationToken: cancellationToken);
            await channel.BasicAckAsync(ea.DeliveryTag, false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Could not confirm dead-letter publish to {Queue}; requeueing original message.",
                NotificationQueues.GenericRequestDeadLetter);
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: true, CancellationToken.None);
        }
    }

    /// <summary>
    /// Khoá chống xử lý trùng, gắn với định danh message của broker.
    ///
    /// <para>Producer không bắt buộc set <c>MessageId</c>, nên khi thiếu ta rơi về
    /// <c>correlationId</c>, rồi tới hash nội dung. Hash nội dung rủi ro hơn: hai message
    /// HỢP LỆ có cùng nội dung sẽ bị gộp làm một. Đây là lựa chọn đánh đổi có ý thức —
    /// mất một thông báo còn hơn gửi trùng, và sẽ được siết khi hợp đồng publish bắt buộc
    /// <c>MessageId</c>.</para>
    /// </summary>
    private string BuildDedupKey(BasicDeliverEventArgs ea)
    {
        var messageId = ea.BasicProperties?.MessageId;
        if (!string.IsNullOrWhiteSpace(messageId))
        {
            return $"generic-rabbit:{messageId}";
        }

        var correlationId = ea.BasicProperties?.CorrelationId;
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            return $"generic-rabbit:{correlationId}";
        }

        var contentHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(ea.Body.Span));
        return $"generic-rabbit-content:{contentHash}";
    }
}
