namespace Ticketing.Booking.Domain;

/// <summary>
/// D10a (chốt 2026-09-30) — liên kết BỀN VỮNG giữa ghế đã giữ và vé của dòng order.
///
/// <para>OrderItem đại diện cho N vé (<c>Quantity</c>), nên <c>InventoryUnitId</c> không
/// thể nằm trực tiếp trên OrderItem. Bảng này là nơi duy nhất giữ "vé số
/// <c>TicketOrdinal</c> của dòng order này là ghế nào", và nó trỏ tới
/// <c>OrderItem</c> chứ không trỏ tới <c>HoldItem</c> — nhờ vậy allocation sống sót
/// sau khi hold hết hạn hoặc bị reclaim.</para>
///
/// <para><b>Thứ tự.</b> <c>TicketOrdinal</c> được gán khi tạo order theo
/// <see cref="HoldItem.SelectionOrdinal"/> — tức đúng thứ tự khách chọn ghế đã được
/// lưu ở lúc giữ chỗ. TUYỆT ĐỐI không suy ra ghế bằng cách sắp xếp id: id không mang
/// ý nghĩa vị trí, và sắp xếp lại sẽ gán sai ghế cho từng vé.</para>
///
/// <para><b>GA.</b> Vé GA không có dòng ở đây. Mỗi TicketType hoặc toàn reserved
/// (SeatMapSectionId có giá trị) hoặc toàn GA, nên đối chiếu "số dòng allocation ==
/// Quantity" là đủ để biết dòng order đó là loại nào; issuer dừng phát hành nếu lệch.</para>
/// </summary>
public sealed class OrderItemSeatAllocation
{
    public Guid Id { get; set; }

    /// <summary>Dòng order sở hữu ghế này.</summary>
    public Guid OrderItemId { get; set; }

    /// <summary>Vị trí vé trong dòng order, 1..Quantity. Duy nhất theo (OrderItemId, TicketOrdinal).</summary>
    public int TicketOrdinal { get; set; }

    /// <summary>
    /// Ghế được bán cho vé này. FK logic sang Inventory — KHÔNG có FK constraint xuyên module
    /// (giống <see cref="HoldItem.InventoryUnitId"/>), nhưng UNIQUE để một ghế chỉ được
    /// gán cho một vé.
    /// </summary>
    public Guid InventoryUnitId { get; set; }

    public OrderItem? OrderItem { get; set; }
}
