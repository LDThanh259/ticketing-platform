using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Api.Controllers;
using Ticketing.Identity;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Chốt chặn ranh giới quyền của màn hình Thành viên.
///
/// <para>Route <c>/attendees</c> được bảo vệ bằng <c>catalog.events.attendees.read</c>; email được
/// che mặc định, quyền <c>catalog.events.attendees.email.read</c> mới cho hiện đủ email. Màn hình
/// này từng lấy tên sự kiện và danh sách suất diễn từ <c>/overview</c> — vốn đòi
/// <c>catalog.events.reports.read</c> — nên người được cấp ĐÚNG quyền xem thành viên lại không
/// mở nổi màn hình thành viên. Metadata đã được đưa vào chính response của <c>/attendees</c>.</para>
///
/// <para>Test ở đây khẳng định yêu cầu trên KHÔNG phải lời hứa miệng: nếu ai đó gắn thêm
/// <c>RequirePermission(reports.read)</c> vào action này thì màn hình lại hỏng theo đúng kiểu
/// trên, và test này đỏ.</para>
/// </summary>
public sealed class OrganizerAttendeeEndpointPermissionTests
{
    private const string AttendeesRead = "catalog.events.attendees.read";
    private const string ReportsRead = "catalog.events.reports.read";

    private static MethodInfo GetAttendees() =>
        typeof(OrganizerEventReportsController).GetMethod(nameof(OrganizerEventReportsController.GetAttendees))
        ?? throw new InvalidOperationException("Không tìm thấy action GetAttendees.");

    [Fact]
    public void GetAttendees_ChiYeuCauQuyenNguoiThamDu()
    {
        var required = GetAttendees()
            .GetCustomAttributes<RequirePermissionAttribute>()
            .Select(a => a.Permission)
            .ToArray();

        Assert.Equal([AttendeesRead], required);
    }

    [Fact]
    public void GetAttendees_EmailKhongDuocHienNeuKhongDuocYeuCau()
    {
        var parameter = GetAttendees().GetParameters().Single(p => p.Name == "includeEmail");
        Assert.Equal(false, parameter.DefaultValue);
    }

    [Fact]
    public void GetAttendees_KhongYeuCauQuyenBaoCao()
    {
        // Nếu test này đổi trạng thái, màn hình Thành viên lại phụ thuộc quyền báo cáo và
        // người chỉ có quyền người tham dự sẽ không mở được màn hình mà quyền cho phép.
        Assert.DoesNotContain(
            ReportsRead,
            GetAttendees().GetCustomAttributes<RequirePermissionAttribute>().Select(a => a.Permission));
    }

    [Fact]
    public void GetAttendees_PhaiCoAuthorize()
    {
        // Thiếu [Authorize] thì action chạy được cho cả khách — và action này trả email người mua.
        var authorize = GetAttendees().GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorize);
        Assert.Equal("RequirePermission", authorize!.Policy);
    }

    [Fact]
    public void Response_DiKemMetadataDeKhongPhaiCanQuyenBaoCao()
    {
        // event + shows đi kèm chính là thứ trước đây phải gọi /overview mới có được.
        // Tên sự kiện và danh sách suất diễn không phải dữ liệu tài chính.
        var properties = typeof(OrganizerAttendeePageDto).GetProperties();

        Assert.Contains(properties, p => p.Name == "Event");
        Assert.Contains(properties, p => p.Name == "Shows");
        Assert.Contains(properties, p => p.Name == "Attendees");
    }

    [Fact]
    public void GetOverview_VanYeuCauQuyenBaoCao()
    {
        // Mốc đối chiếu: endpoint metadata KHÔNG được nới lỏng — số liệu tài chính thì vẫn
        // phải là quyền riêng. Đừng đổi nhầm hai bên.
        var required = typeof(OrganizerEventReportsController)
            .GetMethod(nameof(OrganizerEventReportsController.GetOverview))!
            .GetCustomAttributes<RequirePermissionAttribute>()
            .Select(a => a.Permission)
            .ToArray();

        Assert.Equal([ReportsRead], required);
    }

    [Fact]
    public void GetAttendees_ChiRaDungRouteVaTenThaoTac()
    {
        // Route ổn định là hợp đồng với client đã deploy.
        var httpGet = GetAttendees().GetCustomAttribute<HttpGetAttribute>();

        Assert.NotNull(httpGet);
        Assert.Equal("attendees", httpGet!.Template);
    }

    [Fact]
    public void GetAttendees_TimTheoMaVeHoacGhe_KhongBatBuoc()
    {
        var parameter = GetAttendees().GetParameters().Single(p => p.Name == "q");
        Assert.Equal(typeof(string), parameter.ParameterType);
        Assert.True(parameter.HasDefaultValue);
        Assert.Null(parameter.DefaultValue);
    }
}
