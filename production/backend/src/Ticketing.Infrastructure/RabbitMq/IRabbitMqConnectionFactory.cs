using RabbitMQ.Client;

namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Factory cấp IConnection RabbitMQ (lazy, singleton).
/// Trả về null khi RabbitMQ chưa được bật/cấu hình — caller phải xử lý graceful.
/// </summary>
public interface IRabbitMqConnectionFactory
{
    bool Enabled => true;
    IConnection? GetConnection();
    Task<IConnection?> GetConnectionAsync(CancellationToken ct = default) => Task.FromResult(GetConnection());
}
