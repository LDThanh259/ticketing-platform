using Ticketing.Admission.Persistence;
using Ticketing.Core.Abstractions;

namespace Ticketing.Admission.Application;

/// <summary>Permission được lưu trong bản ghi assignment (D8 Option B).</summary>
public static class AdmissionPermissions
{
    /// <summary>Quyền quét vé tại một (show, gate) cụ thể. KHÔNG cấp theo role.</summary>
    public const string CheckInExecute = "admission.checkin.execute";

    /// <summary>Quyền cấp/thu hồi assignment (Operations provisioning owner).</summary>
    public const string AssignmentManage = "admission.assignment.manage";

    /// <summary>Cho phép cấp assignment ngoài show -4h/+24h mặc định.</summary>
    public const string AssignmentScheduleOverride = "admission.assignment.schedule.override";
}

/// <summary>Kết quả kiểm tra quyền quét vé.</summary>
public enum CheckInAuthorization
{
    /// <summary>Được quét vé tại show/cổng này.</summary>
    Allowed = 0,

    /// <summary>Không có assignment còn hiệu lực cho (staff, show, gate).</summary>
    NotAssigned = 1,

    /// <summary>Chưa đăng nhập / không xác định được staff.</summary>
    Unauthenticated = 2
}

/// <summary>
/// Kiểm tra quyền quét vé cho từng request theo assignment của staff tại show/cổng.
///
/// <para><b>Vì sao assignment chứ không phải permission là nguồn quyết định.</b> Permission
/// trả lời "người này có thuộc tổ chức và có quyền quét vé không", nhưng không trả lời được
/// "ở show nào, cổng nào". Một nhân viên cổng của show A không được quét vé show B. Bản ghi
/// assignment trả lời đúng câu hỏi đó, và <c>org_staff</c> cố ý KHÔNG mang quyền quét vé nào
/// (xem <c>SeedCatalog</c>) — role một mình không bao giờ đủ.</para>
///
/// <para><b>Đọc DB ở mỗi request, không tin claim.</b> Nếu nhét assignment vào token thì nhân
/// viên bị thu hồi vẫn quét được tới khi token hết hạn; D8 yêu cầu thu hồi có hiệu lực ở
/// request kế tiếp.</para>
///
/// <para><b>Không lộ ra show/gate ngoài scope.</b> Hai nhánh "không được phép" và "chưa được
/// gán" đều trả cùng một mã lỗi ở tầng API — không phân biệt, để không dò ra được show nào
/// tồn tại hay ai được gán ở đâu.</para>
/// </summary>
public sealed class CheckInAuthorizationService(
    CheckInAssignmentStore assignments,
    ICurrentUserContext currentUser,
    StaffCheckInEligibility staff,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<CheckInAuthorization> AuthorizeAsync(
        Guid showId, Guid gateId, CancellationToken ct)
        => await AuthorizeAsync(showId, gateId, _time.GetUtcNow().UtcDateTime, ct);

    public async Task<CheckInAuthorization> AuthorizeAsync(
        Guid showId, Guid gateId, DateTime databaseNow, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid staffId) return CheckInAuthorization.Unauthenticated;

        var organizationId = await assignments.FindActiveOrganizationAsync(
            staffId, showId, gateId, databaseNow, ct);
        if (organizationId is not Guid org) return CheckInAuthorization.NotAssigned;

        // Ca còn hiệu lực chưa đủ: người quét phải còn là thành viên (và nhân sự sự kiện khi flag
        // bật). Trả cùng mã "chưa được gán" để không lộ lý do.
        return await staff.IsEligibleAsync(staffId, org, showId, databaseNow, ct)
            ? CheckInAuthorization.Allowed
            : CheckInAuthorization.NotAssigned;
    }
}
