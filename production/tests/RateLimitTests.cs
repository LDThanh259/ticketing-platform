using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Xunit;

[CollectionDefinition("RateLimit", DisableParallelization = true)]
public sealed class RateLimitCollection
{
}

[Collection("RateLimit")]
public class RateLimitTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public RateLimitTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private WebApplicationFactory<Program> IsolatedFactory() => _factory.UseInMemoryIdentity();

    private static WebApplicationFactory<Program> WithRateLimitOverrides(
        WebApplicationFactory<Program> baseFactory,
        params (string Key, string Value)[] overrides)
    {
        // TicketingIdentityOptions được bind sớm trong Program.Main, nên phải override qua
        // env var (giống pattern ManualJsonFormatting) chứ không phải AddInMemoryCollection.
        var envKeys = overrides.Select(o => o.Key.Replace(":", "__")).ToArray();
        try
        {
            for (var i = 0; i < overrides.Length; i++)
            {
                System.Environment.SetEnvironmentVariable(envKeys[i], overrides[i].Value);
            }

            var factory = baseFactory.WithWebHostBuilder(_ => { });
            _ = factory.CreateClient(); // build host để config được bind đúng lúc
            return factory;
        }
        finally
        {
            foreach (var envKey in envKeys)
            {
                System.Environment.SetEnvironmentVariable(envKey, null);
            }
        }
    }

    [Fact]
    public async Task Login_ExceedingPerIpLimit_Returns429_WithRetryAfter()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:LoginLimitPerMinute", "3"));
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 3; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/auth/login");
            req.Headers.Add("X-Forwarded-For", "203.0.113.10");
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Get, "/auth/login");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.10");
        var tooMany = await client.SendAsync(blocked);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooMany.StatusCode);
        Assert.True(tooMany.Headers.Contains("Retry-After"));
        Assert.Equal("60", tooMany.Headers.RetryAfter?.Delta?.TotalSeconds.ToString("0"));
    }

    [Fact]
    public async Task Callback_RepeatedFailures_BlockTemporarily_ByIpAndState()
    {
        var factory = IsolatedFactory();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Threshold mặc định = 5: 5 lần fail liên tiếp (400) → request thứ 6 bị 429.
        for (var i = 0; i < 5; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/auth/callback?code=x&state=state-a");
            req.Headers.Add("X-Forwarded-For", "203.0.113.20");
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Get, "/auth/callback?code=x&state=state-a");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.20");
        var tooMany = await client.SendAsync(blocked);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooMany.StatusCode);

        // State khác (cùng IP) và IP khác (cùng state) không bị ảnh hưởng.
        using var otherState = new HttpRequestMessage(HttpMethod.Get, "/auth/callback?code=x&state=state-b");
        otherState.Headers.Add("X-Forwarded-For", "203.0.113.20");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(otherState)).StatusCode);

        using var otherIp = new HttpRequestMessage(HttpMethod.Get, "/auth/callback?code=x&state=state-a");
        otherIp.Headers.Add("X-Forwarded-For", "203.0.113.21");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(otherIp)).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoints_ExceedingPerIpLimit_Return429()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:AdminLimitPerMinutePerIp", "2"));
        var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
            req.Headers.Add("X-Forwarded-For", "203.0.113.30");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(req)).StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.30");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);

        // IP khác giữ quota riêng.
        using var otherIp = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
        otherIp.Headers.Add("X-Forwarded-For", "203.0.113.31");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(otherIp)).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoints_ExceedingPerUserLimit_Return429_RegardlessOfIp()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:AdminLimitPerMinutePerUser", "2"));
        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");

        for (var i = 0; i < 2; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{40 + i}");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(req)).StatusCode);
        }

        // Cùng actor, IP khác → vẫn bị chặn bởi bucket theo sub.
        using var blocked = new HttpRequestMessage(HttpMethod.Get, "/api/v1/identity/users");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.99");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);
    }

    [Fact]
    public async Task SessionRefresh_ExceedingPerIpLimit_Returns429()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:RefreshLimitPerMinute", "2"));
        var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/session/refresh");
            AddCsrf(req);
            req.Headers.Add("X-Forwarded-For", "203.0.113.50");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(req)).StatusCode);
        }

        using var blocked = new HttpRequestMessage(HttpMethod.Post, "/api/v1/session/refresh");
        AddCsrf(blocked);
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.50");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);
    }

    [Fact]
    public async Task AccountRegister_ExceedingAccountHashLimit_Returns429()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:AccountLimitPerMinutePerAccount", "2"));
        var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var req = JsonPost("/api/v1/account/register", "{\"email\":\"rate@example.com\",\"password\":\"P@ssw0rd!\",\"termsVersion\":\"terms\"}");
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{70 + i}");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(req)).StatusCode);
        }

        using var blocked = JsonPost("/api/v1/account/register", "{\"email\":\"rate@example.com\",\"password\":\"P@ssw0rd!\",\"termsVersion\":\"terms\"}");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.79");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);
    }

    [Fact]
    public async Task MfaVerify_ExceedingChallengeHashLimit_Returns429()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:LoginLimitPerMinutePerAccount", "2"));
        var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var req = JsonPost("/api/v1/account/login/mfa", "{\"challengeId\":\"challenge-a\",\"code\":\"000000\"}");
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{80 + i}");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(req)).StatusCode);
        }

        using var blocked = JsonPost("/api/v1/account/login/mfa", "{\"challengeId\":\"challenge-a\",\"code\":\"000000\"}");
        blocked.Headers.Add("X-Forwarded-For", "203.0.113.89");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(blocked)).StatusCode);
    }

    [Fact]
    public async Task SessionInfo_IsNotRateLimited()
    {
        var factory = WithRateLimitOverrides(IsolatedFactory(), ("Identity:RateLimit:RefreshLimitPerMinute", "2"));
        var client = factory.CreateClient();

        // GET /api/v1/session không nằm trong danh sách bị rate limit.
        for (var i = 0; i < 5; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
            req.Headers.Add("X-Forwarded-For", "203.0.113.60");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(req)).StatusCode);
        }
    }

    [Fact]
    public async Task Callback_SuccessResetsFailureCounter()
    {
        var behavior = new Func<HttpContext, Task>(ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        });

        var middleware = new IdentityRateLimitMiddleware(
            ctx => behavior(ctx),
            new TicketingIdentityOptions(),
            NullLogger<IdentityRateLimitMiddleware>.Instance);

        // 4 failures liên tiếp → chưa đủ ngưỡng 5.
        for (var i = 0; i < 4; i++)
        {
            var ctx = CallbackContext();
            await middleware.InvokeAsync(ctx);
            Assert.Equal(StatusCodes.Status400BadRequest, ctx.Response.StatusCode);
        }

        // Thành công (302) → reset bộ đếm failure.
        behavior = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status302Found;
            return Task.CompletedTask;
        };
        var success = CallbackContext();
        await middleware.InvokeAsync(success);
        Assert.Equal(StatusCodes.Status302Found, success.Response.StatusCode);

        // 5 failures nữa → request thứ 6 bị 429.
        behavior = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return Task.CompletedTask;
        };
        for (var i = 0; i < 5; i++)
        {
            var ctx = CallbackContext();
            await middleware.InvokeAsync(ctx);
            Assert.Equal(StatusCodes.Status400BadRequest, ctx.Response.StatusCode);
        }

        var blocked = CallbackContext();
        await middleware.InvokeAsync(blocked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);
    }

    [Fact]
    public async Task Callback_BlockExpires_AllowsRequestsAgain()
    {
        var options = new TicketingIdentityOptions
        {
            RateLimit = new RateLimitOptions
            {
                LoginLimitPerMinute = 60,
                CallbackLimitPerMinute = 30,
                RefreshLimitPerMinute = 120,
                AdminLimitPerMinutePerIp = 300,
                AdminLimitPerMinutePerUser = 120,
                CallbackFailureThreshold = 2,
                CallbackFailureBlock = TimeSpan.FromMilliseconds(120)
            }
        };

        var middleware = new IdentityRateLimitMiddleware(
            ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Task.CompletedTask;
            },
            options,
            NullLogger<IdentityRateLimitMiddleware>.Instance);

        await middleware.InvokeAsync(CallbackContext());
        await middleware.InvokeAsync(CallbackContext());

        var blocked = CallbackContext();
        await middleware.InvokeAsync(blocked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);

        await Task.Delay(TimeSpan.FromMilliseconds(170));

        var afterBlock = CallbackContext();
        await middleware.InvokeAsync(afterBlock);
        Assert.Equal(StatusCodes.Status400BadRequest, afterBlock.Response.StatusCode);
    }

    [Fact]
    public async Task Callback_BlockKey_UsesIpAndStateComposition()
    {
        var options = new TicketingIdentityOptions
        {
            RateLimit = new RateLimitOptions
            {
                LoginLimitPerMinute = 60,
                CallbackLimitPerMinute = 30,
                RefreshLimitPerMinute = 120,
                AdminLimitPerMinutePerIp = 300,
                AdminLimitPerMinutePerUser = 120,
                CallbackFailureThreshold = 2,
                CallbackFailureBlock = TimeSpan.FromMinutes(1)
            }
        };
        var middleware = new IdentityRateLimitMiddleware(
            ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return Task.CompletedTask;
            },
            options,
            NullLogger<IdentityRateLimitMiddleware>.Instance);

        await middleware.InvokeAsync(CallbackContext(state: "state-a", ip: "10.1.2.3"));
        await middleware.InvokeAsync(CallbackContext(state: "state-a", ip: "10.1.2.3"));

        var blocked = CallbackContext(state: "state-a", ip: "10.1.2.3");
        await middleware.InvokeAsync(blocked);
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);

        var otherState = CallbackContext(state: "state-b", ip: "10.1.2.3");
        await middleware.InvokeAsync(otherState);
        Assert.Equal(StatusCodes.Status400BadRequest, otherState.Response.StatusCode);

        var otherIp = CallbackContext(state: "state-a", ip: "10.1.2.4");
        await middleware.InvokeAsync(otherIp);
        Assert.Equal(StatusCodes.Status400BadRequest, otherIp.Response.StatusCode);
    }

    private static DefaultHttpContext CallbackContext(string state = "unit-state", string ip = "10.1.2.3")
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        ctx.Request.Path = "/auth/callback";
        ctx.Request.QueryString = new QueryString($"?state={state}");
        return ctx;
    }

    private static HttpRequestMessage JsonPost(string path, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        AddCsrf(request);
        return request;
    }

    private static void AddCsrf(HttpRequestMessage request)
    {
        const string csrf = "rate-limit-csrf";
        request.Headers.TryAddWithoutValidation("Cookie", $"XSRF-TOKEN={csrf}");
        request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", csrf);
    }
}
