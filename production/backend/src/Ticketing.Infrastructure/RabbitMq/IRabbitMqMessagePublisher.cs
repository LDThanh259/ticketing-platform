namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Publisher JSON đơn giản lên RabbitMQ — dùng chung cho các module.
/// Queue được khai báo durable trước khi publish.
/// Trả về false (không throw) khi RabbitMQ chưa được cấu hình.
/// </summary>
public interface IRabbitMqMessagePublisher
{
    Task<bool> PublishAsync<T>(string queueName, T message, CancellationToken cancellationToken = default);
}
