namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Client contract strongly-typed của AvailabilityHub (đề án §4).
/// Tách khỏi INotificationHubClient: hai hub KHÔNG dùng chung event contract.
/// Publisher hiện chỉ dùng <see cref="AvailabilityBatch"/> (khuyến nghị đề án —
/// giảm overhead per-message); <see cref="AvailabilityChanged"/> giữ cho contract
/// tương thích tương lai (event đơn lẻ).
/// </summary>
public interface IAvailabilityHubClient
{
    Task AvailabilityChanged(AvailabilityChangedMessage message);

    Task AvailabilityBatch(AvailabilityChangedBatchMessage message);
}
