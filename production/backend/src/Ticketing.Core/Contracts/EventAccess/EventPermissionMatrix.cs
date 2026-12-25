namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>
/// Ma trận quyền cấp sự kiện, nguồn duy nhất cho backend. Frontend nhận danh sách quyền đã tính
/// sẵn qua API, không tự suy luận lại từ vai trò.
///
/// <para>Ba nguồn quyền:</para>
/// <list type="bullet">
/// <item><b>Tổ chức</b>: chủ và quản trị BTC qua <see cref="OrganizationEventsManagePermission"/>
/// và <see cref="OrganizationEventStaffManagePermission"/>.</item>
/// <item><b>Người tạo</b>: quyền BTC cũ của họ, chỉ áp dụng trên sự kiện tự tạo
/// (<see cref="CreatorLegacyPermission"/>). Không bao giờ có quyền quản lý nhân sự.</item>
/// <item><b>Nhân sự sự kiện</b>: cộng dồn quyền của các vai trò còn hiệu lực
/// (<see cref="RolePermissions"/>).</item>
/// </list>
/// </summary>
public static class EventPermissionMatrix
{
    /// <summary>Quyền tổ chức: toàn quyền nghiệp vụ phía BTC trên mọi sự kiện của tổ chức.</summary>
    public const string OrganizationEventsManagePermission = "catalog.events.manage.org";

    /// <summary>Quyền tổ chức: quản lý nhân sự sự kiện trên mọi sự kiện của tổ chức.</summary>
    public const string OrganizationEventStaffManagePermission = "catalog.event_staff.manage.org";

    /// <summary>
    /// Quyền nhận được từ <see cref="OrganizationEventsManagePermission"/>: mọi quyền trừ quản lý
    /// nhân sự (có mã tổ chức riêng) và đủ điều kiện quét (chỉ đến từ vai trò soát vé).
    /// </summary>
    public static IReadOnlyList<string> OrganizationManagerPermissions { get; } = EventPermissions.All
        .Where(permission => permission is not (EventPermissions.StaffManage or EventPermissions.ScannerEligible))
        .ToArray();

    /// <summary>
    /// Quyền theo vai trò ở Đợt 1. Quản lý sự kiện chưa có đơn hàng, tra cứu khách và báo cáo vận
    /// hành: các quyền đó mở ở Đợt 2, sau khi dữ liệu tài chính được tách theo vai trò. Ba vai trò
    /// còn lại đã có quyền theo thiết kế cuối nhưng API Đợt 1 chưa cho gán.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> RolePermissions { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [EventRoleCodes.Manager] =
            [
                EventPermissions.Read,
                EventPermissions.Update,
                EventPermissions.ShowsManage,
                EventPermissions.TicketTypesManage,
                EventPermissions.MapsEdit,
                EventPermissions.MediaUpload
            ],
            [EventRoleCodes.Sales] =
            [
                EventPermissions.Read,
                EventPermissions.OrdersRead,
                EventPermissions.AttendeesRead,
                EventPermissions.TicketsReissue
            ],
            [EventRoleCodes.Accountant] =
            [
                EventPermissions.Read,
                EventPermissions.OrdersRead,
                EventPermissions.FinanceRead,
                EventPermissions.FinanceExport
            ],
            [EventRoleCodes.GateManager] =
            [
                EventPermissions.Read,
                EventPermissions.AttendeesRead,
                EventPermissions.ReportsOperationsRead,
                EventPermissions.GatesManage,
                EventPermissions.CheckInManual
            ],
            // Soát vé chỉ thấy lịch trực của mình qua Admission, không đọc thông tin sự kiện.
            [EventRoleCodes.Scanner] = [EventPermissions.ScannerEligible]
        };

    /// <summary>
    /// Quyền cấp sự kiện của người tạo, ánh xạ từ quyền tổ chức cũ của họ. Người tạo chỉ có quyền
    /// sự kiện khi đang giữ quyền tổ chức tương ứng, như trước khi có nhân sự sự kiện.
    /// </summary>
    public static IReadOnlyDictionary<string, string> CreatorLegacyPermission { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EventPermissions.Read] = "catalog.events.read.own",
            [EventPermissions.Update] = "catalog.events.update",
            [EventPermissions.PayoutUpdate] = "catalog.events.update",
            [EventPermissions.ShowsManage] = "catalog.shows.manage",
            [EventPermissions.TicketTypesManage] = "catalog.tickettypes.manage",
            [EventPermissions.MapsEdit] = "catalog.shows.manage",
            [EventPermissions.MediaUpload] = "media.assets.upload.org",
            [EventPermissions.Submit] = "catalog.events.publish",
            [EventPermissions.Cancel] = "catalog.events.cancel",
            [EventPermissions.OrdersRead] = "catalog.events.reports.read",
            [EventPermissions.AttendeesRead] = "catalog.events.attendees.read",
            [EventPermissions.AttendeesEmailRead] = "catalog.events.attendees.email.read",
            [EventPermissions.TicketsReissue] = "ticketing.tickets.issue.org",
            [EventPermissions.ReportsOperationsRead] = "catalog.events.reports.read",
            [EventPermissions.FinanceRead] = "catalog.events.reports.read",
            [EventPermissions.FinanceExport] = "catalog.events.reports.read",
            [EventPermissions.PaymentsConfirm] = "financial.payments.confirm.manual.org",
            [EventPermissions.PaymentsReview] = "financial.payments.review.org",
            [EventPermissions.GatesManage] = "admission.assignment.manage",
            [EventPermissions.CheckInManual] = "admission.checkin.manual"
        };

    /// <summary>Hợp quyền của các vai trò, bỏ qua mã vai trò lạ.</summary>
    public static IReadOnlySet<string> PermissionsForRoles(IEnumerable<string> roles)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
            if (RolePermissions.TryGetValue(role, out var permissions))
                result.UnionWith(permissions);
        return result;
    }
}
