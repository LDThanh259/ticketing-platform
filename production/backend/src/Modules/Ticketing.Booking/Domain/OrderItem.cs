namespace Ticketing.Booking.Domain;

/// <summary>
/// Một dòng trong Order — ghi lại TicketTypeId và giá tại thời điểm checkout.
/// </summary>
public class OrderItem
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid TicketTypeId { get; set; }
    public string? TicketTypeName { get; set; }
    public long UnitPriceMinor { get; set; }
    public int Quantity { get; set; }

    /// <summary>
    /// D10a: ghế của từng vé trong dòng này. Rỗng với dòng GA — mỗi TicketType hoặc toàn
    /// reserved hoặc toàn GA, nên "có dòng allocation" tự nó đã phân biệt hai loại.
    /// </summary>
    public ICollection<OrderItemSeatAllocation> SeatAllocations { get; set; } = new List<OrderItemSeatAllocation>();

    public Order? Order { get; set; }
}
