using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using Ticketing.Api;
using Ticketing.Identity;
using Ticketing.Identity.Api;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OpenIddictLoginRoutingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public OpenIddictLoginRoutingTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Theory]
    [InlineData("https://tickets.example/my-events?tab=drafts#event", "state", false, "/my-events?tab=drafts#event")]
    [InlineData("/account/security", "state", false, "/account/security")]
    [InlineData("https://other.example/admin", "state", false, "/")]
    [InlineData("/admin", "different-state", false, "/")]
    [InlineData("/admin", "state", true, "/")]
    [InlineData(null, "state", false, "/")]
    public async Task AnonymousAuthorize_GoesToSpaWithDestination_NotAuthorizeOrKickoff(
        string? returnUrl, string state, bool tamper, string expected)
    {
        using var factory = _factory.UseInMemoryIdentity()
            .WithWebHostBuilder(builder => builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"));
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var sessions = services.GetRequiredService<SessionService>();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("auth.example");
        context.Request.Path = "/connect/authorize";
        context.Features.Set(new OpenIddictServerAspNetCoreFeature
        {
            Transaction = new OpenIddictServerTransaction
            {
                Request = new OpenIddictRequest { State = "state", ClientId = "ticketing-bff" }
            }
        });
        if (returnUrl is not null)
        {
            var payload = tamper ? "invalid" : OidcLoginStateCodec.Protect(sessions.LoginStateProtector,
                new OidcLoginState { State = state, ReturnUrl = returnUrl, CodeVerifier = "verifier" });
            context.Request.Headers.Cookie = "oidc_login=" + payload;
        }
        var actionContext = new ActionContext(context, new RouteData(), new ControllerActionDescriptor());
        var controller = new OpenIddictController
        {
            ControllerContext = new ControllerContext(actionContext),
            Url = new UrlHelper(actionContext)
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://tickets.example"
        }).Build();

        var result = Assert.IsType<RedirectResult>(await controller.Authorize(sessions,
            new AuthOptions { AllowedReturnUrls = ["https://tickets.example/"] }, config));

        Assert.Equal("https://tickets.example/auth?redirect=" + Uri.EscapeDataString(expected), result.Url);
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie")); // no new PKCE state before credentials
        var cookie = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("ticketing_auth");
        Assert.Equal("/auth", cookie.LoginPath.Value);
        Assert.Equal("redirect", cookie.ReturnUrlParameter);
    }

    [Fact]
    public async Task LoginRoute_RemainsBffPkceKickoff()
    {
        using var factory = _factory.UseInMemoryIdentity()
            .WithWebHostBuilder(builder => builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/auth/login?returnUrl=%2Faccount%2Fsecurity");

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/connect/authorize", response.Headers.Location!.AbsolutePath);
        Assert.Contains("code_challenge_method=S256", response.Headers.Location.Query);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("oidc_login="));
    }
}
