using Npgsql;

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
    /// Chạy TRỰC TIẾP trên connection/transaction của UoW (không qua EF context enlist —
    /// SetDbConnection/UseTransaction làm hỏng row-lock serialization dưới tải concurrent).
    /// Trả về versions mới của các ghế đã giữ — caller gọi notify SAU commit.
    /// </summary>
    Task<ReserveSeatsResult> TryHoldSeatsAsync(
        Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId,
        DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken ct);

    /// <summary>
    /// Giữ sức chứa GA: tăng HeldQuantity nếu còn capacity.
    /// CHECK constraint chk_bucket_capacity backstop ở DB.
    /// Chạy TRỰC TIẾP trên connection/transaction của UoW (cùng lý do TryHoldSeatsAsync).
    /// </summary>
    Task<ReserveGaResult> TryHoldGaCapacityAsync(
        Guid showId, Guid bucketId, int quantity, Guid holdId,
        DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken ct);

    /// <summary>
    /// Đánh dấu ghế đã bán (khi payment thành công).
    /// </summary>
    Task MarkSoldAsync(
        Guid holdId, DateTime dbNow,
        IReadOnlyCollection<Guid> inventoryUnitIds,
        IReadOnlyDictionary<Guid, int> bucketQuantities,
        CancellationToken ct);

    /// <summary>
    /// Giải phóng hold hết hạn theo batch (ghế — single-statement UPDATE + SKIP LOCKED).
    /// </summary>
    Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct);

    /// <summary>
    /// F1-GA fix — giải phóng GA hold hết hạn theo batch: đánh dấu
    /// inventory_bucket_holds.Released = true rồi decrement HeldQuantity gộp theo bucket.
    /// Trả số ROW hold đã release (không phải số chỗ). Notify sau commit, gộp theo ShowId.
    /// </summary>
    Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct);

    /// <summary>
    /// Gửi notification realtime SAU commit (bên ngoài transaction).
    /// Gọi bởi handler sau khi CommitAsync thành công — tránh await trong transaction.
    /// </summary>
    Task NotifySeatHoldAsync(Guid showId, IReadOnlyDictionary<Guid, long> versions, DateTime expiresAt, CancellationToken ct);
}
