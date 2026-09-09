using Microsoft.Extensions.Logging.Abstractions;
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
        var controller = new AdminMediaController(new FakeMediaRepository(), NullLogger<AdminMediaController>.Instance, user);
        var result = await controller.List();
        Assert.Equal(403, Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task List_RejectsUnboundedPaging()
    {
        var user = new FakeCurrentUser { Permissions = ["media.assets.read.global"] };
        var controller = new AdminMediaController(new FakeMediaRepository(), NullLogger<AdminMediaController>.Instance, user);
        var result = await controller.List(size: 101);
        Assert.Equal(400, Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(result.Result).StatusCode);
    }
}
