namespace Ticketing.Inventory.Application;

/// <summary>
/// Kết quả giữ chỗ theo ghế (reserved seat). All-or-nothing:
/// ReservedCount == RequestedCount khi Success, ngược lại 0 ghế được giữ.
/// Versions: dictionary ghếId → Version MỚI (sau UPDATE) — dùng cho notify SAU commit
/// (tránh query/gọi notifier trong transaction — phá row-lock serialization).
/// </summary>
public sealed record ReserveSeatsResult(
    bool Success,
    int RequestedCount,
    int ReservedCount,
    IReadOnlyDictionary<Guid, long>? Versions = null);

/// <summary>
/// Kết quả giữ chỗ theo sức chứa GA (general admission).
/// Available = số lượng còn trống tại thời điểm kiểm tra.
/// </summary>
public sealed record ReserveGaResult(bool Success, int Available, bool Retryable = false);
