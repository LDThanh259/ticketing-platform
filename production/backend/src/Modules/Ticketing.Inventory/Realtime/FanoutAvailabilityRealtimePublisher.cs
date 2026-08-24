using Ticketing.Inventory.Application;

namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Publisher giai đoạn migration (đề án §4 "Phase migration" và §8 rollout):
/// mỗi batch NOTIFY được fan-out tới CẢ
/// - <see cref="SignalRAvailabilityPublisher"/> (transport đích), và
/// - <see cref="IAvailabilityBroadcaster"/> legacy (nuôi SSE endpoint cũ),
/// để SignalR và SSE cùng hoạt động trong khi frontend chưa chuyển xong.
///
/// Không phát đôi business event: đây là MỘT nguồn NOTIFY duy nhất, chỉ delivery
/// tới hai kênh transport khác nhau trong cửa sổ so sánh (rollout bước 3).
///
/// Khi SSE bị deprecate/xóa ở release cleanup: bỏ registration broadcaster trong
/// AddInventoryModule — fanout tự trở về pure SignalR (legacySseBroadcaster null).
/// </summary>
public sealed class FanoutAvailabilityRealtimePublisher(
    SignalRAvailabilityPublisher signalR,
    IAvailabilityBroadcaster? legacySseBroadcaster) : IAvailabilityRealtimePublisher
{
    public async Task PublishAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct = default)
    {
        // Transport đích trước; lỗi đã được log/best-effort bên trong.
        await signalR.PublishAsync(changes, ct);

        // Legacy SSE trong thời gian migration — broadcast in-memory là fire-and-forget.
        if (legacySseBroadcaster is not null && changes.Count > 0)
        {
            legacySseBroadcaster.Broadcast(changes);
        }
    }
}
