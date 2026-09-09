using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Ticketing.Media.Api.Controllers;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Api;

public sealed class AdminMediaControllerTests
{
    [Fact]
    public async Task List_RequiresGlobalMediaPermission()
    {
        var user = new FakeCurrentUser { Permissions = Array.Empty<string>() };
        var controller = CreateController(user);
        var result = await controller.List();
        Assert.Equal(403, ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result.Result!).StatusCode);
    }

    [Fact]
    public async Task List_RejectsUnboundedPaging()
    {
        var user = new FakeCurrentUser { Permissions = ["media.assets.read.global"] };
        var controller = CreateController(user);
        var result = await controller.List(size: 101);
        Assert.Equal(400, ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result.Result!).StatusCode);
    }

    private static AdminMediaController CreateController(FakeCurrentUser user)
    {
        var controller = new AdminMediaController(new FakeMediaRepository(), NullLogger<AdminMediaController>.Instance, user)
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        return controller;
    }
}
