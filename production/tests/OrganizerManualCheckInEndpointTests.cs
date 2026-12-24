using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Api.Controllers;
using Ticketing.Identity;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Ranh giới quyền và che PII của API check-in thủ công cho Ban tổ chức.
/// Hành vi ghi (vé thu hồi, vé đã vào cổng, Method = Manual) được kiểm trên PostgreSQL thật ở
/// <c>Ticketing.Admission.Tests.CheckInServiceTests</c>.
/// </summary>
public sealed class OrganizerManualCheckInEndpointTests
{
    private const string Manual = "admission.checkin.manual";

    public static TheoryData<string> Actions => new()
    {
        nameof(OrganizerEventCheckInController.SearchTickets),
        nameof(OrganizerEventCheckInController.CheckIn),
    };

    private static MethodInfo Action(string name) =>
        typeof(OrganizerEventCheckInController).GetMethod(name)
        ?? throw new InvalidOperationException($"Không tìm thấy action {name}.");

    [Theory]
    [MemberData(nameof(Actions))]
    public void MoiActionDeuCanDangNhapVaQuyenCheckInThuCong(string name)
    {
        var action = Action(name);

        Assert.Equal("RequirePermission", action.GetCustomAttribute<AuthorizeAttribute>()?.Policy);
        Assert.Equal([Manual], action.GetCustomAttributes<RequirePermissionAttribute>().Select(a => a.Permission));
    }

    [Fact]
    public void RouteNamTrongSuKienCuaToChucHienTai()
    {
        var route = typeof(OrganizerEventCheckInController).GetCustomAttribute<RouteAttribute>();

        Assert.Equal("api/catalog/events/mine/{eventId:guid}/check-in", route?.Template);
        Assert.Equal("tickets", Action(nameof(OrganizerEventCheckInController.SearchTickets))
            .GetCustomAttribute<HttpGetAttribute>()?.Template);
        Assert.Equal("tickets/{ticketId:guid}", Action(nameof(OrganizerEventCheckInController.CheckIn))
            .GetCustomAttribute<HttpPostAttribute>()?.Template);
    }

    [Fact]
    public void KhongNhanOrganizerHayToChucTuClient()
    {
        var parameters = typeof(OrganizerEventCheckInController).GetMethods()
            .Where(m => m.DeclaringType == typeof(OrganizerEventCheckInController))
            .SelectMany(m => m.GetParameters())
            .Select(p => p.Name!.ToLowerInvariant());

        Assert.DoesNotContain(parameters, p => p.Contains("organizer") || p.Contains("organization") || p == "orgid");
        Assert.DoesNotContain(typeof(OrganizerManualCheckInRequest).GetProperties(),
            p => p.Name.Contains("Organiz", StringComparison.Ordinal) || p.Name.Contains("Staff", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0901 234 567", "*** *** 567")]
    [InlineData("+84912000111", "*** *** 111")]
    [InlineData("12", "***")]
    [InlineData(null, null)]
    public void SoDienThoaiChiConBaSoCuoi(string? phone, string? expected) =>
        Assert.Equal(expected, OrganizerEventCheckInController.MaskPhone(phone));

    [Fact]
    public void EmailBiCheMacDinh() =>
        Assert.Equal("l***@example.com", OrganizerEventCheckInController.MaskEmail("lan@example.com"));

    [Fact]
    public void QuyenCheckInThuCongCapChoBanToChuc_KhongChoNhanVienCong()
    {
        Assert.Contains(SeedCatalog.Permissions, p => p.Key == Manual && p.Scope == "organization");
        Assert.Contains(Manual, SeedCatalog.RolePermissionKeys["organizer"]);
        Assert.Contains(Manual, SeedCatalog.RolePermissionKeys["org_owner"]);
        Assert.DoesNotContain(Manual, SeedCatalog.RolePermissionKeys["org_staff"]);
    }
}
