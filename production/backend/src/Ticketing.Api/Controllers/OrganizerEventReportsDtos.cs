using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Models.Paging;
using Ticketing.Ticketing.Domain;

namespace Ticketing.Api.Controllers;

// ============================================================
// Organizer Center — DTO dùng chung cho Tổng quan / Thành viên / Báo cáo.
//
// Mỗi trường số liệu đều kèm nguồn ở tên property. Quy ước chung:
//   * Mọi mốc thời gian là UTC. Header sự kiện mang TimeZone (IANA) để client hiển thị giờ
//     địa phương; Window.TimeZone cho biết khoảng ngày được chia theo lịch nào.
//   * Mọi số tiền là MINOR UNIT của đúng một currency của sự kiện. Một sự kiện chỉ có một
//     currency (Catalog chốt từ đầu), nên cộng dồn không cần quy đổi tỷ giá.
//   * Window là [From, ToExclusive) — To là đầu ngày kế tiếp nên không bỏ sót ngày.
// ============================================================

/// <summary>Khoảng ngày của một báo cáo. `ToExclusive` = null nghĩa là "không chặn trên".</summary>
public sealed record OrganizerWindowDto(DateTime? From, DateTime? ToExclusive)
{
    /// <summary>Múi giờ của <see cref="From"/>/<see cref="ToExclusive"/>.</summary>
    public string TimeZone { get; init; } = "UTC";
}

public sealed record OrganizerEventHeaderDto(
    Guid Id,
    string Title,
    EventStatus Status,
    string Currency,
    DateTime StartAt,
    DateTime EndAt,
    int ShowCount,
    string TimeZone = "Asia/Ho_Chi_Minh");

// ============================================================
// Tổng quan
// ============================================================

/// <summary>
/// KPI tổng quan của một sự kiện.
///
/// <para><b>Nguồn từng chỉ số</b> (không có chỉ số nào suy từ capacity hay trạng thái client):</para>
/// <list type="bullet">
/// <item><c>TicketsIssued</c> — Ticketing: số dòng <c>tickets</c> đang <c>Issued</c>. Chỉ có dòng vé
/// sau khi Payment xác nhận tiền về, nên hold và order chờ/hết hạn không tính vào.</item>
/// <item><c>TicketsRevoked</c> — Ticketing: vé <c>Revoked</c> (chủ yếu do hoàn tiền).</item>
/// <item><c>PaidOrders</c> / <c>GrossRevenueMinor</c> — Booking: đơn <c>Paid</c> trong window.</item>
/// <item><c>RefundedRevenueMinor</c> — Payment: attempt <c>Refunded</c> (đã xác minh tiền về từ
/// provider). Giao dịch chưa settle vẫn giữ trạng thái Pending nên không bị trừ nhầm.</item>
/// <item><c>CheckedIn</c> — Admission: số dòng <c>check_ins</c> của các show thuộc sự kiện.</item>
/// </list>
///
/// <para><b>Giữa các chỉ số không cộng trừ chéo:</b> <c>Gross − Refunded = Net</c> là bất biến
/// của tiền; <c>CheckedIn</c> là số vé, không suy từ doanh thu hay capacity.</para>
///
/// <para><b><c>Net</c> KHÔNG phải tiền sau phí.</b> <c>Net</c> vẫn là "tiền vé vào trừ tiền hoàn đã
/// xác nhận". Phí nền tảng, phí provider và payout được trả ở báo cáo doanh thu riêng và không
/// làm đổi nghĩa trường hiện hữu.</para>
/// </summary>
public sealed record OrganizerEventOverviewDto(
    OrganizerEventHeaderDto Event,
    OrganizerWindowDto Window,
    int TicketsIssued,
    int TicketsRevoked,
    int PaidOrders,
    long GrossRevenueMinor,
    long RefundedRevenueMinor,
    int CheckedIn,
    string Currency,
    IReadOnlyList<OrganizerShowTotalDto> ByShow,
    IReadOnlyList<OrganizerTicketTypeTotalDto> ByTicketType)
{
    /// <summary>Doanh thu thực = gross − hoàn đã xác nhận. Có thể âm nếu hoàn vượt gross trong khoảng.</summary>
    public long NetRevenueMinor => GrossRevenueMinor - RefundedRevenueMinor;
}

/// <summary>Tổng hợp toàn bộ sự kiện của tổ chức đang được chọn. Tiền luôn tách theo currency.</summary>
public sealed record OrganizerPortfolioOverviewDto(
    int EventCount,
    int PublishedEventCount,
    int TicketsIssued,
    int TicketsRevoked,
    int CheckedIn,
    int PaidOrders,
    IReadOnlyList<OrganizerPortfolioCurrencyDto> ByCurrency,
    IReadOnlyList<OrganizerPortfolioEventDto> Events);

public sealed record OrganizerPortfolioCurrencyDto(
    string Currency,
    int PaidOrders,
    long GrossRevenueMinor,
    long RefundedRevenueMinor)
{
    public long NetRevenueMinor => GrossRevenueMinor - RefundedRevenueMinor;
}

public sealed record OrganizerPortfolioEventDto(
    Guid EventId,
    string Title,
    EventStatus Status,
    string Currency,
    DateTime StartAt,
    DateTime EndAt,
    int ShowCount,
    int TicketsIssued,
    int TicketsRevoked,
    int CheckedIn,
    int PaidOrders,
    long GrossRevenueMinor,
    long RefundedRevenueMinor)
{
    public long NetRevenueMinor => GrossRevenueMinor - RefundedRevenueMinor;

    /// <summary>Múi giờ IANA của sự kiện để hiển thị StartAt/EndAt.</summary>
    public string TimeZone { get; init; } = "Asia/Ho_Chi_Minh";

    /// <summary>Catalog: tổng capacity hạng vé của các suất chưa hủy. 0 khi chưa khai báo hạng vé.</summary>
    public int Capacity { get; init; }
}

/// <summary>Tổng theo suất diễn. Ghép từ Ticket (vé) + Booking (đơn) + Admission (check-in).</summary>
public sealed record OrganizerShowTotalDto(
    Guid ShowId,
    DateTime StartAt,
    DateTime EndAt,
    ShowStatus Status,
    int TicketsIssued,
    int TicketsRevoked,
    int CheckedIn,
    DateTime? FirstCheckedInAt,
    DateTime? LastCheckedInAt,
    int PaidOrders,
    long GrossRevenueMinor,
    long RefundedRevenueMinor)
{
    /// <summary>Gross − hoàn đã xác nhận. Không trừ phí nền tảng hoặc phí provider.</summary>
    public long NetRevenueMinor => GrossRevenueMinor - RefundedRevenueMinor;
}

/// <summary>
/// Vé bán theo hạng vé. Nguồn là dòng <c>order_items</c> của đơn <c>Paid</c> — cùng nguồn với gross
/// revenue nên số vé và số tiền luôn khớp nhau (một đơn đã trả tiền là một lần phát hành vé).
/// </summary>
public sealed record OrganizerTicketTypeTotalDto(
    Guid TicketTypeId,
    Guid ShowId,
    string TicketTypeName,
    int TicketsIssued,
    long RevenueMinor);

// ============================================================
// Thành viên / người tham dự
// ============================================================

/// <summary>
/// Một vé đã phát hành — tức một người tham dự.
///
/// <para><b>PII tối thiểu:</b> chỉ có <see cref="BuyerEmail"/>. Tên và số điện thoại không được
/// trả — chúng nằm ở Booking và không cần cho màn hình vận hành này. Không có dữ liệu thanh toán
/// nào (số tiền, provider, mã giao dịch) trong response.</para>
///
/// <para><b>Không trả <c>actorId</c>.</b> Định danh nội bộ ổn định theo thời gian và cho phép
/// ghép dữ liệu giữa các sự kiện; màn hình này không dùng nó nên không có lý do gửi đi.</para>
/// </summary>
public sealed record OrganizerAttendeeDto(
    Guid TicketId,
    Guid ShowId,
    Guid? OrderId,
    string? SeatLabel,
    TicketStatus Status,
    string? RevokeReason,
    DateTime IssuedAt,
    bool CheckedIn,
    string? BuyerEmail);

/// <summary>Một suất diễn dùng để dựng bộ lọc — chỉ có mốc thời gian, không có số liệu bán hàng.</summary>
public sealed record OrganizerShowRefDto(Guid ShowId, DateTime StartAt, DateTime EndAt, ShowStatus Status);

/// <summary>
/// Trang người tham dự kèm metadata để dựng giao diện.
///
/// <para><b>Vì sao metadata nằm ở đây chứ không lấy từ <c>/overview</c>.</b> Tên sự kiện và
/// danh sách suất diễn là <i>tên miền của chính bộ lọc</i> này: chọn suất nào để xem vé. Để
/// lấy chúng từ <c>/overview</c> thì màn hình này phải cần <c>catalog.events.reports.read</c> —
/// tức người được cấp đúng quyền xem người tham dự lại không mở nổi màn hình người tham dự.
/// Metadata là dữ liệu không nhạy cảm, nên trả kèm ở đây và bỏ hẳn nhu cầu quyền báo cáo.</para>
/// </summary>
public sealed record OrganizerAttendeePageDto(
    OrganizerEventHeaderDto Event,
    IReadOnlyList<OrganizerShowRefDto> Shows,
    PagedResult<OrganizerAttendeeDto> Attendees);

/// <summary>Event filter option returned with the all-events attendee list.</summary>
public sealed record OrganizerPortfolioAttendeeEventDto(Guid EventId, string Title, EventStatus Status, DateTime StartAt, string TimeZone = "Asia/Ho_Chi_Minh");

/// <summary>One issued ticket with its owning event, suitable for paging across an organizer portfolio.</summary>
public sealed record OrganizerPortfolioAttendeeDto(
    Guid TicketId,
    Guid EventId,
    string EventTitle,
    Guid ShowId,
    DateTime ShowStartAt,
    string? SeatLabel,
    TicketStatus Status,
    DateTime IssuedAt,
    bool CheckedIn,
    string? BuyerEmail);

public sealed record OrganizerPortfolioAttendeePageDto(
    IReadOnlyList<OrganizerPortfolioAttendeeEventDto> Events,
    PagedResult<OrganizerPortfolioAttendeeDto> Tickets);

// ============================================================
// Báo cáo
// ============================================================

public sealed record OrganizerRevenueSummaryDto(
    int PaidOrders,
    int TicketsIssued,
    int TicketsRevoked,
    int CheckedIn,
    long GrossRevenueMinor,
    long RefundedRevenueMinor,
    long NetRevenueMinor,
    long PlatformFeeMinor,
    long PlatformFeeRefundedMinor,
    long? ProviderFeeMinor,
    string ProviderFeeStatus,
    long? OrganizerPayableMinor,
    string? PayoutStatus);

/// <summary>Một dòng đơn hàng. Không có email: báo cáo không cần, và <c>/attendees</c> mới là nơi trả PII.</summary>
public sealed record OrganizerOrderDto(
    Guid OrderId,
    Guid ShowId,
    string Status,
    long AmountMinor,
    string Currency,
    int TicketQuantity,
    DateTime CreatedAt,
    DateTime? PaidAt,
    long RefundedAmountMinor,
    long TicketSubtotalMinor,
    long PlatformFeeMinor,
    long PlatformFeeRefundedMinor,
    long VatOnFeeMinor,
    long BuyerTotalMinor,
    long? ProviderFeeMinor,
    string ProviderFeeStatus,
    long? OrganizerPayableMinor,
    string? PayoutStatus);

/// <summary>Báo cáo doanh thu/hiệu quả. Dùng CHUNG nguồn số liệu với <c>/overview</c>.</summary>
public sealed record OrganizerRevenueReportDto(
    OrganizerEventHeaderDto Event,
    OrganizerWindowDto Window,
    string Currency,
    OrganizerRevenueSummaryDto Summary,
    IReadOnlyList<OrganizerShowTotalDto> ByShow,
    PagedResult<OrganizerOrderDto> Orders);
