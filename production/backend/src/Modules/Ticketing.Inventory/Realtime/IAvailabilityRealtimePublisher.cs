namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Publisher realtime availability — đầu ra cuối cùng của chuỗi delivery:
///   write transaction → pg_notify → InventoryNotifyListener → <see cref="IAvailabilityRealtimePublisher"/>
///   → SignalR group "availability:show:{showId}".
/// Listener là nguồn phát DUY NHẤT (sau khi NOTIFY đã deliver, tức transaction đã commit).
/// Cấm gọi publisher từ HTTP controller hoặc trước commit (đề án §6/§10).
/// </summary>
public interface IAvailabilityRealtimePublisher
{
    /// <summary>
    /// Gửi một batch thay đổi tới group theo từng ShowId.
    /// Phải best-effort: lỗi gửi không được ném ra làm chết listener hay rollback
    /// transaction đã commit — client phục hồi bằng snapshot REST + resync.
    /// </summary>
    Task PublishAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct = default);
}
