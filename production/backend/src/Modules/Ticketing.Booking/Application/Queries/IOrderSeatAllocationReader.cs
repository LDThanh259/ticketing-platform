namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// D10a: allocation ghế đã chụp, Ticketing đọc qua contract này để ghi snapshot lên vé.
///
/// <para>Đây là bản chụp metadata tại thời điểm MUA: label, section và map version của show
/// lúc tạo order. Vé không bao giờ tự tra lại Inventory/Catalog — nếu không, một show đã bỏ
/// hoặc đổi map sẽ làm vé mang map version không còn áp dụng.</para>
/// </summary>
/// <param name="TicketOrdinal">Vị trí vé trong dòng order, khớp <c>Ticket.Ordinal</c>.</param>
public sealed record OrderSeatAllocationSnapshot(
    Guid OrderItemId,
    int TicketOrdinal,
    Guid InventoryUnitId,
    string SeatLabel,
    Guid SectionId,
    Guid ShowId,
    Guid? MapVersionId);

/// <summary>
/// Contract Booking → Ticketing: đọc allocation của một order đã thanh toán.
/// Module Ticketing không đọc DbContext của Booking và không tự suy ra ghế từ hold.
///
/// <para>Quy tắc bắt buộc phía Ticketing: dòng order CÓ allocation là vé reserved và số
/// allocation phải bằng <c>Quantity</c>; dòng KHÔNG có allocation là vé GA và mọi trường ghế
/// để null. Lệch thì dừng phát hành chứ không phát vé thiếu snapshot.</para>
/// </summary>
public interface IOrderSeatAllocationReader
{
    /// <summary>Allocation của một order, sắp theo (order_item_id, ticket_ordinal). Order không tồn tại trả rỗng.</summary>
    Task<IReadOnlyList<OrderSeatAllocationSnapshot>> GetByOrderAsync(
        Guid orderId, CancellationToken cancellationToken = default);

}
