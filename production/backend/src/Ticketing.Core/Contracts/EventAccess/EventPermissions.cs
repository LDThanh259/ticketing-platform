namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>
/// Mã quyền cấp sự kiện. Đây là hằng số trong code, không lưu trong bảng <c>permissions</c>
/// và không bao giờ nằm trong danh sách quyền chung của session: quyền trên sự kiện chỉ được
/// tính qua <see cref="IEventAccessEvaluator"/> cho đúng một sự kiện.
/// </summary>
public static class EventPermissions
{
    public const string Read = "event.read";
    /// <summary>Sửa thông tin sự kiện, trừ tài khoản nhận tiền.</summary>
    public const string Update = "event.update";
    public const string PayoutUpdate = "event.payout.update";
    public const string ShowsManage = "event.shows.manage";
    public const string TicketTypesManage = "event.tickettypes.manage";
    /// <summary>Chỉnh sơ đồ suất diễn và sao chép sơ đồ từ địa điểm của tổ chức (chỉ đọc nguồn).</summary>
    public const string MapsEdit = "event.maps.edit";
    public const string MediaUpload = "event.media.upload";
    public const string Submit = "event.submit";
    public const string Cancel = "event.cancel";
    /// <summary>Xem đơn hàng: tổng tiền từng đơn và trạng thái thanh toán, không có phí hay thực nhận.</summary>
    public const string OrdersRead = "event.orders.read";
    /// <summary>Tra cứu vé, khách tham dự; email đã che.</summary>
    public const string AttendeesRead = "event.attendees.read";
    public const string AttendeesEmailRead = "event.attendees.email.read";
    public const string TicketsReissue = "event.tickets.reissue";
    public const string ReportsOperationsRead = "event.reports.operations.read";
    /// <summary>Doanh thu, phí, thực nhận, đối soát.</summary>
    public const string FinanceRead = "event.finance.read";
    public const string FinanceExport = "event.finance.export";
    public const string PaymentsConfirm = "event.payments.confirm";
    /// <summary>Đối soát đơn với nhà cung cấp thanh toán; tách khỏi xác nhận thủ công.</summary>
    public const string PaymentsReview = "event.payments.review";
    public const string StaffManage = "event.staff.manage";
    public const string GatesManage = "event.gates.manage";
    public const string CheckInManual = "event.checkin.manual";
    /// <summary>Đủ điều kiện được xếp ca quét QR. Quét thật còn cần ca trực còn hiệu lực.</summary>
    public const string ScannerEligible = "event.scanner.eligible";

    public static IReadOnlyList<string> All { get; } =
    [
        Read, Update, PayoutUpdate, ShowsManage, TicketTypesManage, MapsEdit, MediaUpload,
        Submit, Cancel, OrdersRead, AttendeesRead, AttendeesEmailRead, TicketsReissue,
        ReportsOperationsRead, FinanceRead, FinanceExport, PaymentsConfirm, PaymentsReview, StaffManage,
        GatesManage, CheckInManual, ScannerEligible
    ];

    public static bool IsKnown(string permission) => All.Contains(permission, StringComparer.Ordinal);
}
