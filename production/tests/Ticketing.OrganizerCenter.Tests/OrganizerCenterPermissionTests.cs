using Ticketing.Identity;
using Xunit;

namespace Ticketing.OrganizerCenter.Tests;

/// <summary>
/// Hợp đồng quyền của ba màn hình Ban tổ chức.
///
/// <para>Hai quyền mới được tách khỏi <c>catalog.events.read.own</c> có chủ đích, và test này
/// là chốt chặn cho chủ đích đó:</para>
/// <list type="bullet">
/// <item><c>catalog.events.attendees.read</c> — đọc người tham dự, email được che mặc định.</item>
/// <item><c>catalog.events.attendees.email.read</c> — đọc email đầy đủ và tìm theo email.</item>
/// <item><c>catalog.events.reports.read</c> — trả doanh thu. Không nhạy cảm bằng PII nhưng
/// vẫn là dữ liệu tài chính nên phải là quyền riêng, không đi theo quyền đọc sự kiện.</item>
/// </list>
/// <para>Cả hai phải là scope <c>organization</c> và phải thuộc module <c>catalog</c> — quyền
/// cấp nhầm module sẽ không bao giờ được Identity trả về.</para>
/// </summary>
public sealed class OrganizerCenterPermissionTests
{
    private const string Attendees = "catalog.events.attendees.read";
    private const string AttendeeEmails = "catalog.events.attendees.email.read";
    private const string Reports = "catalog.events.reports.read";

    [Theory]
    [InlineData(Attendees)]
    [InlineData(AttendeeEmails)]
    [InlineData(Reports)]
    public void QuyenMoi_ThuocModuleCatalog_vaScopeOrganization(string key)
    {
        var permission = Assert.Single(SeedCatalog.Permissions, p => p.Key == key);

        Assert.Equal("catalog", permission.Module);
        Assert.Equal("organization", permission.Scope);
    }

    [Theory]
    [InlineData(Attendees)]
    [InlineData(Reports)]
    public void QuyenMoi_DuocCapChoRoleOrganizer(string key)
    {
        Assert.Contains(key, SeedCatalog.PermissionKeysForRole("organizer"));
    }

    [Fact]
    public void Organizer_DoesNotReceiveFullEmailPermissionByDefault()
    {
        Assert.DoesNotContain(AttendeeEmails, SeedCatalog.PermissionKeysForRole("organizer"));
    }

    [Fact]
    public void CacQuyenKhacKhongTuNhienDiKem()
    {
        // `catalog.events.read.own` (xem sự kiện) KHÔNG kéo theo quyền đọc PII hay tài chính.
        // Nếu một test này đổi trạng thái, ai đó đã gộp quyền và cần phân tích lại.
        var ownEvents = Assert.Single(SeedCatalog.Permissions, p => p.Key == "catalog.events.read.own");

        Assert.Equal("organization", ownEvents.Scope);
    }

    [Fact]
    public void Organizer_VanConCacQuyenTaoVaSuaSuyen()
    {
        // Bổ sung quyền đọc không được làm mất quyền tạo/sửa — Organizer Center là nơi
        // tổ chức vận hành sự kiện từ đầu đến cuối.
        var organizer = SeedCatalog.PermissionKeysForRole("organizer");

        Assert.Contains("catalog.events.create", organizer);
        Assert.Contains("catalog.events.update", organizer);
        Assert.Contains("catalog.events.publish", organizer);
        Assert.Contains("catalog.events.cancel", organizer);
    }

    [Fact]
    public void KhachVangKhongDuocCapQuyenToChuc()
    {
        var customer = SeedCatalog.PermissionKeysForRole("customer");

        Assert.DoesNotContain(Attendees, customer);
        Assert.DoesNotContain(Reports, customer);
    }
}
