using System.Text;
using System.Text.Json;
using RabbitMQ.Client;

namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Implementation IRabbitMqMessagePublisher.
/// </summary>
public sealed class RabbitMqMessagePublisher : IRabbitMqMessagePublisher
{
    private readonly IRabbitMqConnectionFactory _connectionFactory;
    private readonly ILogger<RabbitMqMessagePublisher> _logger;

    public RabbitMqMessagePublisher(
        IRabbitMqConnectionFactory connectionFactory,
        ILogger<RabbitMqMessagePublisher> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public Task<bool> PublishAsync<T>(
        string queueName,
        T message,
        CancellationToken cancellationToken = default)
        => PublishCoreAsync(queueName, message, messageId: null, cancellationToken);

    public Task<bool> PublishAsync<T>(
        string queueName,
        string messageId,
        T message,
        CancellationToken cancellationToken = default)
        => PublishCoreAsync(queueName, message, messageId, cancellationToken);

    private async Task<bool> PublishCoreAsync<T>(
        string queueName,
        T message,
        string? messageId,
        CancellationToken cancellationToken)
    {
        var connection = _connectionFactory.GetConnection();
        if (connection == null)
        {
            _logger.LogWarning(
                "RabbitMQ is not configured; skipping publish to queue {Queue}.", queueName);
            return false;
        }

        try
        {
            var json = JsonSerializer.Serialize(message);
            var body = Encoding.UTF8.GetBytes(json);

            var channel = messageId is null
                ? await connection.CreateChannelAsync(cancellationToken: cancellationToken)
                : await connection.CreateChannelAsync(
                    new CreateChannelOptions(
                        publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true),
                    cancellationToken);
            try
            {
                if (queueName == NotificationQueues.GenericRequest)
                {
                    await NotificationQueues.DeclareGenericRequestQueuesAsync(channel, cancellationToken);
                }
                else
                {
                    await channel.QueueDeclareAsync(
                        queue: queueName,
                        durable: true,
                        exclusive: false,
                        autoDelete: false,
                        arguments: null,
                        cancellationToken: cancellationToken);
                }

                var properties = new BasicProperties
                {
                    Persistent = true,
                    ContentType = "application/json",
                    MessageId = messageId ?? Guid.NewGuid().ToString("n")
                };

                await channel.BasicPublishAsync(
                    exchange: string.Empty,
                    routingKey: queueName,
                    mandatory: false,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: cancellationToken);

                _logger.LogInformation(
                    "Published message to RabbitMQ queue {Queue} ({Bytes} bytes).",
                    queueName, body.Length);
                return true;
            }
            finally
            {
                await channel.CloseAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish message to RabbitMQ queue {Queue}.", queueName);
            return false;
        }
    }
}
