using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Ticketing.Media.Api.Controllers;
using Ticketing.Media.Application;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Api;

/// <summary>
/// Trước đợt sửa này, <c>List</c> chặn quyền bằng <c>ICurrentUserContext.HasPermission</c> — đọc
/// claim <c>permissions</c> mà token không bao giờ phát hành, nên endpoint luôn 403 và cả hai
/// test cũ chỉ chứng minh được "không ai vào được". Test mới khẳng định cả chiều ngược lại: quyền
/// thật thì vào được, và vào đúng phạm vi tổ chức.
/// </summary>
public sealed class AdminMediaControllerTests
{
    private static readonly Guid Organization = Guid.NewGuid();

    [Fact]
    public async Task List_Denies_WhenTheCallerHasNoMediaPermission()
    {
        var controller = CreateController(out _, granted: false, organizationId: null);
        Assert.Equal(403, StatusOf(await controller.List()));
    }

    [Fact]
    public async Task List_Denies_WhenTheOrganizationHeaderIsMissing()
    {
        // Thiếu header = không xác định được phạm vi. Mặc định "toàn cục" ở đây sẽ biến một
        // quyền cấp trong tổ chức thành khả năng đọc asset của mọi tổ chức.
        var controller = CreateController(out _, granted: true, organizationId: null);
        Assert.Equal(403, StatusOf(await controller.List()));
    }

    [Fact]
    public async Task List_Allows_WhenThePermissionIsGrantedForThatOrganization()
    {
        var controller = CreateController(out _, granted: true, Organization);
        Assert.Equal(200, StatusOf(await controller.List()));
    }

    [Fact]
    public async Task List_ScopesTheQueryToTheCallersOrganization()
    {
        var controller = CreateController(out var repository, granted: true, Organization);

        await controller.List();

        Assert.Equal(Organization, repository.LastGetAllOrganizationId);
    }

    [Fact]
    public async Task List_RejectsUnboundedPaging()
    {
        var controller = CreateController(out _, granted: true, Organization);
        Assert.Equal(400, StatusOf(await controller.List(size: 101)));
    }

    private static int StatusOf<T>(Microsoft.AspNetCore.Mvc.ActionResult<T> result) =>
        ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result.Result!).StatusCode
        ?? throw new InvalidOperationException("Kết quả không phải status code.");

    private static AdminMediaController CreateController(
        out FakeMediaRepository repository, bool granted, Guid? organizationId)
    {
        var permissions = new FakeOrgPermissionEvaluator();
        if (granted) permissions.Granted.Add(MediaPermissions.ReadGlobal);

        var http = new DefaultHttpContext();
        if (organizationId is { } org) http.Request.Headers["X-Organization-Id"] = org.ToString();

        repository = new FakeMediaRepository();
        return new AdminMediaController(
            repository, NullLogger<AdminMediaController>.Instance, new FakeCurrentUser(), permissions)
        { ControllerContext = new() { HttpContext = http } };
    }
}