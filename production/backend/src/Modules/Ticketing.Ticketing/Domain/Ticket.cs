namespace Ticketing.Ticketing.Domain;

/// <summary>
/// Một vé = một admission unit đã được trả tiền. Số vé của một order luôn bằng tổng
/// <c>Quantity</c> của các <c>OrderItem</c>.
///
/// Định danh duy nhất (TICKETING-001):
///   - <see cref="Id"/>: UUID sinh QUY ĐỊNH (deterministic) từ
///     (<see cref="OrderItemId"/>, <see cref="Ordinal"/>) → replay trả lại ĐÚNG id cũ,
///     không sinh vé mới mang id khác cho cùng một admission unit;
///   - (<see cref="OrderItemId"/>, <see cref="Ordinal"/>): có UNIQUE constraint ở DB —
///     đây là hàng rào cuối cùng chống vé trùng, không phải kiểm tra ở tầng application.
/// </summary>
public sealed class Ticket
{
    public Guid Id { get; set; }

    /// <summary>Dòng order đã thanh toán sinh ra vé này (FK → order_items).</summary>
    public Guid OrderItemId { get; set; }

    /// <summary>Thứ tự 1..Quantity trong dòng order. Duy nhất theo (OrderItemId, Ordinal).</summary>
    public int Ordinal { get; set; }

    /// <summary>Show lấy từ hold của order — không lấy từ payload của provider/event.</summary>
    public Guid ShowId { get; set; }

    /// <summary>Chủ vé = <c>Order.ActorId</c>, đọc từ DB chứ không tin event.</summary>
    public Guid ActorId { get; set; }

    // D9 (chốt 2026-09-30): snapshot ghế tại thời điểm phát hành. Cột CỐ Ý nullable vì vé GA
    // không có ghế; migration additive nên mọi vé đã phát hành trước đây giữ nguyên null.
    //
    // CHƯA được ghi bởi TicketIssuer: owner chỉ duyệt phần schema, phần liên kết bền vững
    // giữa ghế đã giữ và vé là câu hỏi ownership/migration order của D10 (còn mở), và cấm
    // ghép ghế với ordinal bằng cách sắp xếp id. Không đưa ghế vào QR (D5).

    /// <summary>Ghế đã bán cho vé này. <c>null</c> = vé GA (hoặc vé cũ phát hành trước D9).</summary>
    public Guid? InventoryUnitId { get; set; }

    /// <summary>Nhãn ghế lúc phát hành (vd "A-12"), copy từ <c>InventoryUnit</c>.</summary>
    public string? SeatLabel { get; set; }

    /// <summary>Section của ghế lúc phát hành, copy từ <c>TicketType.SeatMapSectionId</c>.</summary>
    public Guid? SectionId { get; set; }

    /// <summary>Map version lúc phát hành — bản bất biến, không đọc lại từ Show vì Show có thể bỏ map.</summary>
    public Guid? MapVersionId { get; set; }

    public TicketStatus Status { get; set; }

    /// <summary>
    /// Version của token vé. Hiện luôn = 1 vì chưa có thao tác nào làm vô hiệu token;
    /// TICKETING-003 (revoke) sẽ tăng nó, TICKETING-002 dùng nó trong QR. Giữ cột ngay
    /// từ đầu để thêm feature sau không phải viết migration mới cho dữ liệu đang có.
    /// </summary>
    public int TokenVersion { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Chỉ là "bảng giả" để EF sinh FK thật sang <c>order_items(id)</c> của BookingDbContext:
/// <c>OrderItem</c> là entity của context khác nên không thể dùng làm principal trực tiếp.
/// Bảng này KHÔNG được tạo — nó bị loại khỏi migrations và chỉ tồn tại trong model.
/// </summary>
public sealed class OrderItemLink
{
    public Guid Id { get; set; }
}
