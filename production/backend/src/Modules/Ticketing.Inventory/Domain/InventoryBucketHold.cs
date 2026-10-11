using Ticketing.Inventory.Domain.Enums;

namespace Ticketing.Inventory.Domain;

/// <summary>
/// F1-GA fix — track số lượng GA đang giữ theo từng hold, phía Inventory.
///
/// Vì sao tồn tại: <see cref="InventoryBucket.HeldQuantity"/> chỉ là TỔNG cộng dồn,
/// không biết từng phần thuộc hold nào -> khi hold hết hạn/bị huỷ không thể hoàn trả
/// đúng số lượng -> rò rỉ capacity vĩnh viễn (F1). Bảng này là nguồn để sweep
/// decrement chính xác, đồng thời cờ <see cref="Released"/> chống double-decrement:
///   - Hold hết hạn  -> sweep đánh dấu Released=true và trừ HeldQuantity (1 statement).
///   - Hold chuyển Sold (MarkSoldAsync) -> đánh dấu Released=true NGAY trong cùng
///     transaction, KHÔNG trừ HeldQuantity (vì số đó sẽ chuyển sang SoldQuantity ở
///     luồng payment) -> sweep sau này không trừ nhầm.
///
/// Không có FK sang Booking.holds (cross-module reference bằng Guid — ADR-010).
/// </summary>
public class InventoryBucketHold
{
    public Guid Id { get; set; }

    /// <summary>Hold của Booking sở hữu phần giữ này.</summary>
    public Guid HoldId { get; set; }

    public Guid BucketId { get; set; }

    /// <summary>Số chỗ GA đang giữ (>0 — CHECK constraint).</summary>
    public int Quantity { get; set; }

    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// true = đã được hoàn trả (sweep) hoặc đã chuyển Sold (MarkSoldAsync).
    /// Sweep chỉ quét Released = false — chống double-decrement.
    /// </summary>
    public bool Released { get; set; }

    /// <summary>Set when this reservation moves from held capacity to sold capacity.</summary>
    public DateTime? SoldAt { get; set; }

    public DateTime CreatedAt { get; set; }
}
