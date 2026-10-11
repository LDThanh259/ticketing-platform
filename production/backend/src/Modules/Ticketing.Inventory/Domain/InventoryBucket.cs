namespace Ticketing.Inventory.Domain;

/// <summary>
/// Sức chứa GA (General Admission) cho một Show — số lượng không phân biệt vị trí.
/// SellableCapacity bất biến sau Provision. Available = SellableCapacity - SoldQuantity - HeldQuantity.
/// CHECK constraint chk_bucket_capacity đảm bảo held + sold &lt;= sellable ở tầng DB.
/// </summary>
public class InventoryBucket
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }
    public Guid TicketTypeId { get; set; }

    public int SellableCapacity { get; set; }
    public int SoldQuantity { get; set; }
    public int HeldQuantity { get; set; }
    /// <summary>Monotonic concurrency version used to reconcile GA realtime changes with snapshots.</summary>
    public long Version { get; set; }

    /// <summary>Số lượng còn trống (không lưu DB — computed).</summary>
    public int Available => SellableCapacity - SoldQuantity - HeldQuantity;
}
