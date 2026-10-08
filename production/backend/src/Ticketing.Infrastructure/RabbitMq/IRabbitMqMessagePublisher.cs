namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Publisher JSON đơn giản lên RabbitMQ — dùng chung cho các module.
/// Queue được khai báo durable trước khi publish.
/// Trả về false (không throw) khi RabbitMQ chưa được cấu hình.
/// </summary>
public interface IRabbitMqMessagePublisher
{
    Task<bool> PublishAsync<T>(string queueName, T message, CancellationToken cancellationToken = default);

    /// <summary>Publishes with a caller-supplied stable RabbitMQ message ID.</summary>
    Task<bool> PublishAsync<T>(
        string queueName,
        string messageId,
        T message,
        CancellationToken cancellationToken = default)
        => PublishAsync(queueName, message, cancellationToken);
}
