namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// Consumer cho một outbox message — module implement interface này để đăng ký
/// xử lý event type tương ứng. Đăng ký qua DI; RoutingOutboxPublisher resolve
/// tất cả consumer và dispatch message theo EventType.
/// </summary>
public interface IOutboxMessageConsumer
{
    /// <summary>Event type mà consumer này xử lý (vd "catalog.event.published").</summary>
    string EventType { get; }

    /// <summary>Xử lý message. Đã có inbox dedup bên trong nếu cần.</summary>
    Task HandleAsync(OutboxMessage message, CancellationToken ct);
}