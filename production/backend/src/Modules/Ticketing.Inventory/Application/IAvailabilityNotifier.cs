using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Thông báo thay đổi tồn kho qua realtime transport.
/// Được gọi trong cùng transaction ghi (Hold/Release/Sell), trước khi commit:
/// PostgreSQL NOTIFY chỉ deliver sau commit nên delivery tự động đúng ngữ nghĩa
/// "chỉ thông báo khi thay đổi thực sự được lưu".
/// Implementation thật: Postgres NOTIFY (AvailabilityNotifier) → listener từng instance
/// → SignalR group qua IAvailabilityRealtimePublisher.
/// </summary>
public interface IAvailabilityNotifier
{
    Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct);
}

/// <summary>
/// No-op notifier — dùng khi không có Postgres (dev/test InMemory):
/// không có NOTIFY nên cũng không có realtime delivery.
/// </summary>
public sealed class NullAvailabilityNotifier : IAvailabilityNotifier
{
    public Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct) =>
        Task.CompletedTask;
}
