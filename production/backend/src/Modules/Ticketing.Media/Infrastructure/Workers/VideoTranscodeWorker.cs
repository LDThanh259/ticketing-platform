using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.RabbitMq;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;
using Ticketing.Media.Options;

namespace Ticketing.Media.Infrastructure.Workers;

/// <summary>
/// Lắng nghe queue <c>media.video.transcode</c> trên RabbitMQ.
/// Khi nhận request, đọc video từ storage, transcode sang bản chuẩn 720p mp4
/// và sinh thumbnail từ frame đầu. Nếu RabbitMQ chưa cấu hình → graceful disable.
/// </summary>
public sealed class VideoTranscodeWorker : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly MediaModuleOptions _options;
    private readonly ILogger<VideoTranscodeWorker> _logger;

    public VideoTranscodeWorker(
        IRabbitMqConnectionFactory connectionFactory,
        IServiceProvider serviceProvider,
        IOptions<MediaModuleOptions> options,
        ILogger<VideoTranscodeWorker> logger)
    {
        _connectionFactory = connectionFactory;
        _serviceProvider = serviceProvider;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await MediaTranscodeService.VerifyFfmpegAvailableAsync(_options.Transcode.FfmpegPath, stoppingToken);

        var connection = _connectionFactory.GetConnection();
        if (connection == null)
        {
            _logger.LogWarning("RabbitMQ unavailable; VideoTranscodeWorker disabled.");
            return;
        }

        var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MediaQueues.VideoTranscodeDeadLetter,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MediaQueues.VideoTranscodeRetry,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-message-ttl"] = 60_000,
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = MediaQueues.VideoTranscode
            },
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MediaQueues.VideoTranscode,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = MediaQueues.VideoTranscodeRetry
            },
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
            await HandleMessageAsync(channel, ea, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: MediaQueues.VideoTranscode,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("VideoTranscodeWorker started on queue {Queue}", MediaQueues.VideoTranscode);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected khi stop.
        }
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetString(ea.Body.ToArray());
        VideoTranscodeRequest? request = null;

        try
        {
            request = JsonSerializer.Deserialize<VideoTranscodeRequest>(body, JsonOptions);
            if (request == null)
            {
                _logger.LogWarning("Received null VideoTranscodeRequest; acking.");
                await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
                return;
            }

            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<MediaTranscodeService>();

            await service.TranscodeAsync(request, cancellationToken);

            _logger.LogInformation("Transcoded video {MediaId}.", request.MediaId);
            await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
        }
        catch (Exception ex)
        {
            var attempts = GetDeathCount(ea.BasicProperties.Headers, MediaQueues.VideoTranscode) + 1;
            if (attempts >= _options.Transcode.MaxAttempts)
            {
                if (request is not null)
                {
                    try
                    {
                        using var scope = _serviceProvider.CreateScope();
                        var service = scope.ServiceProvider.GetRequiredService<MediaTranscodeService>();
                        await service.MarkFailedAsync(
                            request.MediaId,
                            $"Video transcoding failed after {attempts} attempts: {ex.GetType().Name}: {ex.Message}",
                            CancellationToken.None);
                    }
                    catch (Exception failureUpdateException)
                    {
                        _logger.LogCritical(
                            failureUpdateException,
                            "Could not persist terminal transcode failure for media {MediaId}.",
                            request.MediaId);
                    }
                }

                await SendToDeadLetterAsync(channel, ea, body, cancellationToken);
                _logger.LogError(ex, "Failed to transcode video after {Attempts} attempts; sent to {Queue}.", attempts, MediaQueues.VideoTranscodeDeadLetter);
                await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
                return;
            }

            _logger.LogError(ex, "Failed to transcode video; dead-lettering to retry queue.");
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: false, cancellationToken);
        }
    }

    public static long GetDeathCount(IDictionary<string, object?>? headers, string queueName)
    {
        if (headers is null ||
            !headers.TryGetValue("x-death", out var value) ||
            value is not IList<object> deaths)
        {
            return 0;
        }

        return deaths
            .OfType<IDictionary<string, object>>()
            .Where(death => HeaderString(death, "queue") == queueName)
            .Sum(death => HeaderLong(death, "count"));
    }

    private static string? HeaderString(IDictionary<string, object> headers, string key)
        => headers.TryGetValue(key, out var value)
            ? value switch
            {
                string text => text,
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                _ => value.ToString()
            }
            : null;

    private static long HeaderLong(IDictionary<string, object> headers, string key)
        => headers.TryGetValue(key, out var value)
            ? value switch
            {
                long n => n,
                int n => n,
                ulong n => (long)n,
                byte[] bytes when long.TryParse(Encoding.UTF8.GetString(bytes), out var n) => n,
                _ => 0
            }
            : 0;

    private static Task SendToDeadLetterAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        string body,
        CancellationToken cancellationToken)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = ea.BasicProperties.ContentType ?? "application/json",
            MessageId = ea.BasicProperties.MessageId ?? Guid.NewGuid().ToString("n")
        };

        return channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: MediaQueues.VideoTranscodeDeadLetter,
            mandatory: false,
            basicProperties: properties,
            body: Encoding.UTF8.GetBytes(body),
            cancellationToken: cancellationToken).AsTask();
    }
}
