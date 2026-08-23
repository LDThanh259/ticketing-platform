using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Thông báo thay đổi tồn kho realtime (SSE).
/// Được gọi sau mỗi thao tác ghi thành công (Hold/Release/Sell),
/// trong cùng transaction, trước khi commit.
/// Phase 5 sẽ cung cấp implementation thật (Postgres NOTIFY + broadcaster).
/// </summary>
public interface IAvailabilityNotifier
{
    Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct);
}

/// <summary>
/// No-op notifier — dùng mặc định cho tới khi Phase 5 implement realtime.
/// </summary>
public sealed class NullAvailabilityNotifier : IAvailabilityNotifier
{
    public Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct) =>
        Task.CompletedTask;
}
