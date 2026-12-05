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
    /// Historical seat snapshot, unique within this order item. Expired orders retain it
    /// when another hold reclaims the seat. Inventory owns current hold/sale state;
    /// Ticketing enforces one issued ticket per show/seat.
    /// </summary>
    public Guid InventoryUnitId { get; set; }

    /// <summary>
    /// Nhãn ghế chụp lúc tạo order (ví dụ "A-12"). Không đọc lại lúc phát hành: định nghĩa ghế
    /// có thể đổi theo map version.
    /// </summary>
    public string SeatLabel { get; set; } = string.Empty;

    /// <summary>Section của ghế lúc tạo order, chụp từ <c>TicketType.SeatMapSectionId</c>.</summary>
    public Guid SectionId { get; set; }

    /// <summary>Show that owns this seat. Copied from the hold at order creation.</summary>
    public Guid ShowId { get; set; }

    /// <summary>Legacy map version; new allocations leave it null.</summary>
    public Guid? MapVersionId { get; set; }

    /// <summary>When the seat was released for resale; null while active.</summary>
    public DateTime? ReleasedAt { get; set; }

    public OrderItem? OrderItem { get; set; }
}
