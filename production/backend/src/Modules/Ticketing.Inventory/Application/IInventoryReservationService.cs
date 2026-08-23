namespace Ticketing.Inventory.Application;

/// <summary>
/// Service layer giữ chỗ (hold) kho hàng.
/// Transaction do caller quản lý — service này không tự commit/rollback.
/// Hậu kỳ Phase 5: mỗi thao tác ghi thành công gọi <see cref="IAvailabilityNotifier.NotifyAsync"/>
/// trong cùng transaction, trước khi return.
/// </summary>
public interface IInventoryReservationService
{
    /// <summary>
    /// Giữ ghế: conditional UPDATE, all-or-nothing.
    /// Chỉ giữ ghế Available hoặc Held đã hết hạn.
    /// </summary>
    Task<ReserveSeatsResult> TryHoldSeatsAsync(
        Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct);

    /// <summary>
    /// Giữ sức chứa GA: tăng HeldQuantity nếu còn capacity.
    /// CHECK constraint chk_bucket_capacity backstop ở DB.
    /// </summary>
    Task<ReserveGaResult> TryHoldGaCapacityAsync(
        Guid showId, Guid bucketId, int quantity, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct);

    /// <summary>
    /// Đánh dấu ghế đã bán (khi payment thành công).
    /// </summary>
    Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct);

    /// <summary>
    /// Giải phóng hold hết hạn theo batch.
    /// </summary>
    Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct);
}