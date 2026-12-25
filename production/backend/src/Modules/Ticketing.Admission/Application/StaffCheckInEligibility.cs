using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Admission.Application;

/// <summary>
/// Điều kiện về NGƯỜI quét, bổ sung cho điều kiện về ca trực (show, cổng, thời gian) của
/// <see cref="CheckInAssignmentStore"/>. Hỏi ở mọi đường quét: quét online, danh sách ca của tôi,
/// tải gói offline và đồng bộ offline.
///
/// <list type="bullet">
/// <item>Luôn (không phụ thuộc flag): người quét phải còn là thành viên BTC của tổ chức ghi trên
/// ca, không rời và không tạm ngưng từ trước thời điểm quét. Trước đây chỉ có bảng ca trực được
/// xét, nên thành viên bị tạm ngưng vẫn quét được khi ca chưa bị thu hồi.</item>
/// <item>Khi <see cref="FeatureNames.EventMembershipV1"/> bật: thêm điều kiện nhân sự sự kiện có
/// vai trò soát vé còn hiệu lực tại thời điểm quét.</item>
/// </list>
/// Không cache: thu hồi phải có hiệu lực ở request kế tiếp.
/// </summary>
public sealed class StaffCheckInEligibility(
    IOrganizationStaffDirectory organizations,
    IFeatureFlags features,
    IEventStaffDirectory? eventStaff = null)
{
    public Task<bool> IsEligibleAsync(
        Guid staffUserId, Guid organizationId, Guid showId, DateTime at, CancellationToken ct)
        => IsEligibleAsync(staffUserId, organizationId, showId, at, null, ct);

    /// <param name="eventMemberId">Lần tham gia sự kiện ghi trên ca. Khi có, lần tham gia đủ điều
    /// kiện tại <paramref name="at"/> phải đúng là nó: người bị thu hồi rồi được phân công lại có
    /// bản ghi mới, nên ca cấp theo bản ghi cũ không sống lại khi Admission chưa kịp nhận tin thu
    /// hồi. Ca cũ chưa gắn lần tham gia (null) chỉ xét theo người và thời điểm.</param>
    public async Task<bool> IsEligibleAsync(
        Guid staffUserId, Guid organizationId, Guid showId, DateTime at, Guid? eventMemberId, CancellationToken ct)
    {
        var membership = await organizations.GetMembershipAsync(organizationId, staffUserId, ct);
        if (!IsMemberAt(membership, at)) return false;

        if (!features.IsEnabled(FeatureNames.EventMembershipV1)) return true;
        if (eventStaff is null) return false;
        var eligibility = await eventStaff.GetScannerEligibilityAsync(staffUserId, showId, at, ct);
        return eligibility.Eligible && eligibility.OrganizationId == organizationId
               && (eventMemberId is null || eligibility.EventMemberId == eventMemberId);
    }

    /// <summary>
    /// Thành viên tại thời điểm <paramref name="at"/>. Đã rời thì từ chối luôn, kể cả lượt quét
    /// offline trước lúc rời: Identity chưa lưu thời điểm rời, nên không đoán. Đây là giới hạn đã
    /// biết, ghi trong kế hoạch nhân sự sự kiện mục 6.4.
    /// </summary>
    internal static bool IsMemberAt(OrganizationMembershipSnapshot? membership, DateTime at) =>
        membership is not null
        && membership.Status != "left"
        && !(membership.Status == "suspended" && (membership.SuspendedAt is null || membership.SuspendedAt <= at));
}
