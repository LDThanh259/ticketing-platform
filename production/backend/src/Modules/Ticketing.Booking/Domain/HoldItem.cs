namespace Ticketing.Booking.Domain;

/// <summary>
/// Một dòng trong Hold — trỏ tới đúng 1 ghế (InventoryUnitId) HOẶC đúng 1 bucket GA (BucketId),
/// không bao giờ cả hai (CHECK constraint chk_hold_item_target).
/// </summary>
public class HoldItem
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public Guid? InventoryUnitId { get; set; }
    public Guid? BucketId { get; set; }
    public int Quantity { get; set; }

    public Hold? Hold { get; set; }
}
