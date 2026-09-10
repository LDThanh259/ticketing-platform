using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.RabbitMq;
using Ticketing.Media.Infrastructure.RabbitMq.Messages;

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
    private readonly ILogger<VideoTranscodeWorker> _logger;

    public VideoTranscodeWorker(
        IRabbitMqConnectionFactory connectionFactory,
        IServiceProvider serviceProvider,
        ILogger<VideoTranscodeWorker> logger)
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
            _logger.LogWarning("RabbitMQ unavailable; VideoTranscodeWorker disabled.");
            return;
        }

        var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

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

        try
        {
            var request = JsonSerializer.Deserialize<VideoTranscodeRequest>(body, JsonOptions);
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
            _logger.LogError(ex, "Failed to transcode video; dead-lettering to retry queue.");
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: false, cancellationToken);
        }
    }
}
