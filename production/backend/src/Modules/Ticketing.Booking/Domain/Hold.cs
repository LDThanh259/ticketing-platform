namespace Ticketing.Booking.Domain;

/// <summary>
/// Một lần giữ chỗ (giỏ hàng) của một khách hàng cho một Show.
/// Chứa nhiều HoldItem — mỗi item trỏ tới 1 ghế (InventoryUnitId) hoặc 1 bucket GA (BucketId).
/// </summary>
public class Hold
{
    public Guid Id { get; set; }
    public Guid ShowId { get; set; }

    /// <summary>Định danh khách hàng — Guid theo ICurrentUserContext.UserId.</summary>
    public Guid ActorId { get; set; }

    public HoldStatus Status { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }

    public ICollection<HoldItem> Items { get; set; } = new List<HoldItem>();
}
