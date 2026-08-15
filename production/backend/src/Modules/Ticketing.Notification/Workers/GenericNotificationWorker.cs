using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Notification.Application.Messages;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Constants;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Workers;

/// <summary>
/// Worker lắng nghe queue notification.generic-request trên RabbitMQ.
/// Các module khác publish <see cref="GenericNotificationRequest"/> vào queue này
/// để yêu cầu tạo thông báo. Nếu RabbitMQ chưa cấu hình, worker tự tắt (graceful).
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

        var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: NotificationConstants.GenericRequestQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
            await HandleMessageAsync(channel, ea, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: NotificationConstants.GenericRequestQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation(
            "Generic Notification Worker started on queue {Queue}",
            NotificationConstants.GenericRequestQueue);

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
            var request = JsonSerializer.Deserialize<GenericNotificationRequest>(body, JsonOptions);
            if (request == null)
            {
                _logger.LogWarning("Received null GenericNotificationRequest; acking.");
                await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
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
                payload: request.Payload);

            _logger.LogInformation(
                "Processed generic notification request. User: {UserId}, Template: {Template}",
                request.TargetUserId, request.TemplateCode);

            await channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process generic notification request; nacking without requeue.");
            await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: false, cancellationToken);
        }
    }
}
