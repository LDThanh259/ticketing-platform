namespace Ticketing.Booking.Domain;

/// <summary>
/// Đơn hàng được tạo từ Hold (checkout). Kế thừa ExpiresAt từ Hold.
/// Mỗi Order có duy nhất 1 Hold (UNIQUE constraint trên hold_id).
/// </summary>
public class Order
{
    public Guid Id { get; set; }
    public Guid HoldId { get; set; }
    public Guid ActorId { get; set; }
    public OrderStatus Status { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "VND";
    public DateTime ExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public Hold? Hold { get; set; }
}
