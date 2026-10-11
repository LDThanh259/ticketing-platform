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

    /// <summary>Event/show details frozen from the paid-order snapshot at issuance.</summary>
    public string? EventName { get; set; }

    public DateTime? ShowStartAt { get; set; }

    public string? VenueName { get; set; }

    /// <summary>Chủ vé = <c>Order.ActorId</c>, đọc từ DB chứ không tin event.</summary>
    public Guid ActorId { get; set; }

    // D9 (chốt 2026-09-30): snapshot ghế tại thời điểm phát hành. Cột CỐ Ý nullable vì vé GA
    // không có ghế; migration additive nên mọi vé đã phát hành trước đây giữ nguyên null.
    // Nguồn: allocation do Booking chụp lúc tạo order (D10a) và `TicketIssuer` chép sang đây;
    // KHÔNG đọc lại Inventory/Catalog lúc phát hành và không đưa ghế vào QR (D5).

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
    /// Version của token vé. Tăng mỗi lần vé bị thu hồi nên mọi QR đã phát trước đó lập tức
    /// không còn khớp (TICKETING-003). Khách nhận vé là <c>1</c>.
    /// </summary>
    public int TokenVersion { get; set; }

    /// <summary>Number of successful QR issuances, for abuse investigation.</summary>
    public long QrIssueCount { get; set; }

    public DateTime? LastQrIssuedAt { get; set; }

    /// <summary>
    /// Thời điểm vé bị thu hồi (UTC, lấy từ <c>NOW()</c> của DB). <c>null</c> = vé còn hiệu lực.
    /// Cột nullable để migration additive không phải ghi lại dữ liệu vé đang có.
    /// </summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>
    /// Mã lý do thu hồi, ví dụ <c>payment_refunded</c> (TICKETING-003). Mã ổn định để audit
    /// và báo cáo vận hành; KHÔNG ghi chuỗi tự do từ provider/event.
    /// </summary>
    public string? RevokeReason { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Audit row for a QR issuance/re-issuance. The token itself is never persisted.</summary>
public sealed class TicketQrIssueAudit
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid ActorId { get; set; }
    public int TokenVersion { get; set; }
    public DateTime IssuedAt { get; set; }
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

/// <summary>Bounded retry state for permanently failing paid-order ticket issuance.</summary>
public sealed class TicketIssuanceFailure
{
    public Guid OrderId { get; set; }
    public int AttemptCount { get; set; }
    public string LastErrorCode { get; set; } = string.Empty;
    public DateTime LastFailedAt { get; set; }
}
