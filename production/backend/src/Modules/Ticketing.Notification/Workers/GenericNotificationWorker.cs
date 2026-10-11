using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Infrastructure.RabbitMq.Messages;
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
/// <para><b>Không nuốt message lỗi.</b> Trước đây mọi exception đều bị <c>nack(requeue: false)</c>
/// ngay. Message đó biến mất: nếu môi trường không gắn DLX bằng policy bên ngoài thì không
/// gì cả, còn nếu có thì không có worker nào đọc DLQ. Nay message hỏng được đẩy vào DLQ do
/// chính mã nguồn khai báo, có log đủ để điều tra và phát lại.</para>
///
/// <para><b>Chống gửi trùng.</b> Redelivery sau sự cố (hoặc khi producer publish lại cùng
/// messageId) sẽ tạo thông báo thứ hai nếu không có khoá. Worker gắn mỗi request với
/// messageId của broker làm <c>dedupKey</c>, nên lần xử lý lại gặp lại đúng thông báo cũ và
/// chỉ gửi lại kênh chưa thành công.</para>
/// </summary>
public sealed class GenericNotificationWorker : BackgroundService
{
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
        var connection = _connectionFactory.GetConnection();
        if (connection == null)
        {
            _logger.LogWarning("RabbitMQ unavailable; GenericNotificationWorker disabled.");
            return;
        }

        var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true),
            stoppingToken);

        await DeclareQueuesAsync(channel, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
            await HandleMessageAsync(channel, ea, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: NotificationQueues.GenericRequest,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation(
            "Generic Notification Worker started on queue {Queue}",
            NotificationQueues.GenericRequest);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected khi stop.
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

            using var scope = _serviceProvider.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

            await notificationService.CreateNotificationAsync(
                request.TargetUserId,
                request.TemplateCode,
                request.Data,
                (NotificationType)(request.NotificationType ?? (int)NotificationType.System),
                actionCode: request.ActionCode,
                payload: request.Payload,
                dedupKey: BuildDedupKey(ea));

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
            await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to process generic notification request; routing to DLQ {Queue}.",
                NotificationQueues.GenericRequestDeadLetter);
            await DeadLetterAsync(channel, ea, cancellationToken);
        }
    }

    private async Task DeadLetterAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        CancellationToken cancellationToken)
    {
        try
        {
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = ea.BasicProperties.ContentType,
                MessageId = ea.BasicProperties.MessageId,
                CorrelationId = ea.BasicProperties.CorrelationId,
                Headers = ea.BasicProperties.Headers
            };
            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: NotificationQueues.GenericRequestDeadLetter,
                mandatory: true,
                basicProperties: properties,
                body: ea.Body,
                cancellationToken: cancellationToken);
            await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Could not confirm dead-letter publish to {Queue}; requeueing original message.",
                NotificationQueues.GenericRequestDeadLetter);
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: true, cancellationToken);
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
