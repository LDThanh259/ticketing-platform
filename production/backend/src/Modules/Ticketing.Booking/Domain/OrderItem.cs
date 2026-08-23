namespace Ticketing.Booking.Domain;

/// <summary>
/// Một dòng trong Order — ghi lại TicketTypeId và giá tại thời điểm checkout.
/// </summary>
public class OrderItem
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid TicketTypeId { get; set; }
    public long UnitPriceMinor { get; set; }
    public int Quantity { get; set; }

    public Order? Order { get; set; }
}
