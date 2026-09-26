using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// Rate limit cho public Booking API (Booking:RateLimit).
///
/// Cấu hình test cố ý nhỏ (vài request) để test chạy nhanh và không phụ thuộc thời gian
/// chờ window — chỉ cần chứng minh cơ chế, không chứng minh ngưỡng production.
///
/// Lưu ý về IP: trong test, "reverse proxy" là chính test server nên đã khai báo
/// 127.0.0.1 là KnownProxy (xem TestSessionFactory.UseInMemoryIdentity). Nhờ đó các
/// test gửi X-Forwarded-For để mô phỏng IP khác nhau. Test
/// <see cref="ClientSpoofedXForwardedFor_DoesNotBypassIpQuota"/> dựng riêng một
/// factory KHÔNG khai báo proxy nào để chứng minh mặc định bỏ qua header đó.
/// </summary>
[Collection("RateLimit")]
public class BookingRateLimitTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const int ReadPerActor = 3;
    private const int ReadPerIp = 8;
    private const int WritePerActor = 2;
    private const int WritePerIp = 6;

    private readonly WebApplicationFactory<Program> _factory;

    public BookingRateLimitTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private WebApplicationFactory<Program> LimitedFactory() => _factory
        .UseInMemoryIdentity()
        .WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Booking:RateLimit:ReadPermitPerActor", ReadPerActor.ToString());
            builder.UseSetting("Booking:RateLimit:ReadPermitPerIp", ReadPerIp.ToString());
            builder.UseSetting("Booking:RateLimit:WritePermitPerActor", WritePerActor.ToString());
            builder.UseSetting("Booking:RateLimit:WritePermitPerIp", WritePerIp.ToString());
            builder.UseSetting("Booking:RateLimit:Window", "00:10:00");
        });

    /// <summary>Factory KHÔNG khai báo proxy tin cậy — mặc định an toàn của production.</summary>
    private WebApplicationFactory<Program> NoTrustedProxyFactory() => _factory
        .WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.UseSetting("ReverseProxy:KnownProxies:0", "");
            builder.UseSetting("ReverseProxy:KnownProxies:1", "");
            // Ngân sách actor nới rộng để IP là yếu tố chặn duy nhất — đó mới là thứ
            // một header giả mạo có thể nhắm tới.
            builder.UseSetting("Booking:RateLimit:ReadPermitPerIp", ReadPerIp.ToString());
            builder.UseSetting("Booking:RateLimit:ReadPermitPerActor", "1000");
            builder.UseSetting("Booking:RateLimit:Window", "00:10:00");
        });

    private static async Task<HttpClient> ClientAsync(
        WebApplicationFactory<Program> factory, Guid? userId = null)
    {
        var client = factory.CreateClient();
        var secret = await TestSessionFactory.CreateOidcSessionAsync(factory, userId);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}");
        return client;
    }

    private static Task<HttpResponseMessage> GetOrderListAsync(HttpClient client, string? forwardedFor = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/booking/orders");
        if (forwardedFor is not null) req.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(req);
    }

    // ======================================================================
    // 429 + Problem Details
    // ======================================================================

    [Fact]
    public async Task ExceedingActorReadLimit_Returns429_WithProblemDetailsAndRetryAfter()
    {
        await using var factory = LimitedFactory();
        using var client = await ClientAsync(factory);

        for (var i = 0; i < ReadPerActor; i++)
        {
            using var ok = await GetOrderListAsync(client, "198.51.100.7");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var blocked = await GetOrderListAsync(client, "198.51.100.7");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);

        // Problem Details đúng convention của repo: code SỐ, type, title, correlationId.
        Assert.Equal("application/problem+json", blocked.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        Assert.Equal(429, root.GetProperty("status").GetInt32());
        Assert.Equal(global::Ticketing.Core.Resources.BusinessErrorCodes.RateLimited,
            root.GetProperty("code").GetInt32());
        Assert.StartsWith("https://httpstatuses.com/429", root.GetProperty("type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("correlationId").GetString()));

        // Retry-After hợp lý — không âm, không 0.
        Assert.True(blocked.Headers.Contains("Retry-After"));
        var retry = int.Parse(blocked.Headers.GetValues("Retry-After").First());
        Assert.InRange(retry, 1, 3600);
    }

    [Fact]
    public async Task Limit_DoesNotRevealWhetherResourceExists()
    {
        await using var factory = LimitedFactory();
        using var client = await ClientAsync(factory);

        // Cùng IP, cùng actor: dùng id hold KHÔNG tồn tại.
        for (var i = 0; i < ReadPerActor; i++)
        {
            using var warm = await client.GetAsync($"/api/booking/holds/{Guid.NewGuid()}");
            Assert.Equal(HttpStatusCode.NotFound, warm.StatusCode);
        }

        using var blocked = await client.GetAsync($"/api/booking/holds/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var limitedBody = await blocked.Content.ReadAsStringAsync();

        // 429 phải y hệt lúc vượt ngưỡng ở endpoint không có tài nguyên nào.
        Assert.DoesNotContain("not found", limitedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hold", limitedBody, StringComparison.OrdinalIgnoreCase);
    }

    // ======================================================================
    // Partition theo actor và theo IP hoạt động độc lập
    // ======================================================================

    [Fact]
    public async Task ActorBudget_IsIndependentPerAccount_SameIp()
    {
        await using var factory = LimitedFactory();
        using var a1 = await ClientAsync(factory, Guid.NewGuid());
        using var a2 = await ClientAsync(factory, Guid.NewGuid());

        // Actor A dùng hết ngân sách riêng.
        for (var i = 0; i < ReadPerActor; i++)
        {
            using var ok = await GetOrderListAsync(a1, "198.51.100.20");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var blockedA = await GetOrderListAsync(a1, "198.51.100.20");
        Assert.Equal(HttpStatusCode.TooManyRequests, blockedA.StatusCode);

        // Cùng IP nhưng tài khoản khác vẫn dùng được.
        using var okB = await GetOrderListAsync(a2, "198.51.100.20");
        Assert.Equal(HttpStatusCode.OK, okB.StatusCode);
    }

    [Fact]
    public async Task IpBudget_IsSharedAcrossAccounts_FromSameSource()
    {
        await using var factory = LimitedFactory();
        using var client = await ClientAsync(factory, Guid.NewGuid());
        const string ip = "198.51.100.55";

        // Mỗi lần gọi một tài khoản khác nhau để CHỨNG MINH ngân sách IP dùng chung:
        // tài khoản nào cũng chưa chạm ngưỡng actor riêng, nhưng tổng vẫn phải bị chặn.
        for (var i = 0; i < ReadPerIp; i++)
        {
            using var scoped = await ClientAsync(factory, Guid.NewGuid());
            using var res = await GetOrderListAsync(scoped, ip);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        using var blocked = await GetOrderListAsync(client, ip);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task DifferentIps_GetSeparateIpBudgets()
    {
        await using var factory = LimitedFactory();

        // Dùng mỗi lần một tài khoản để ngân sách IP là yếu tố chặn, không phải actor.
        for (var i = 0; i < ReadPerIp; i++)
        {
            using var scoped = await ClientAsync(factory, Guid.NewGuid());
            using var res = await GetOrderListAsync(scoped, "198.51.100.30");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        using var blocked = await GetOrderListAsync(await ClientAsync(factory, Guid.NewGuid()), "198.51.100.30");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);

        // IP khác -> ngân sách IP riêng, vẫn dùng được.
        using var okOther = await GetOrderListAsync(await ClientAsync(factory, Guid.NewGuid()), "198.51.100.31");
        Assert.Equal(HttpStatusCode.OK, okOther.StatusCode);
    }

    [Fact]
    public async Task ChangingIp_DoesNotResetAnExhaustedActorBudget()
    {
        await using var factory = LimitedFactory();
        using var client = await ClientAsync(factory, Guid.NewGuid());

        // Ngân sách actor gắn với TÀI KHOẢN, không gắn với IP — đổi IP không cấp lại quota.
        // Đây là lý do phải partition theo cả hai chiều.
        for (var i = 0; i < ReadPerActor; i++)
        {
            using var ok = await GetOrderListAsync(client, "198.51.100.40");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var ip in new[] { "198.51.100.40", "198.51.100.41", "198.51.100.42" })
        {
            using var blocked = await GetOrderListAsync(client, ip);
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        }
    }

    // ======================================================================
    // Forwarded headers: client không tự giả mạo được IP
    // ======================================================================

    [Fact]
    public async Task ClientSpoofedXForwardedFor_DoesNotBypassIpQuota()
    {
        // KHÔNG khai báo proxy nào -> X-Forwarded-For của client bị bỏ qua hoàn toàn.
        await using var factory = NoTrustedProxyFactory();
        using var client = await ClientAsync(factory, Guid.NewGuid());

        // Mỗi request mang một X-Forwarded-For khác nhau. Nếu app tin header này thì
        // mỗi lần là một IP mới và không bao giờ bị chặn. Remote IP thật vẫn là loopback
        // cho mọi request nên ngân sách IP phải cạn.
        for (var i = 0; i < ReadPerIp; i++)
        {
            using var res = await GetOrderListAsync(client, $"203.0.113.{i}");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        using var blocked = await GetOrderListAsync(client, "203.0.113.99");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    // ======================================================================
    // Behavior không đổi: auth, owner scope, dưới ngưỡng vẫn dùng được
    // ======================================================================

    [Fact]
    public async Task UnderLimit_KeepsAuthAndOwnerScopeBehaviour()
    {
        await using var factory = LimitedFactory();

        // Không có session -> 401 như trước, KHÔNG phải 429.
        using var anonymous = factory.CreateClient();
        using var unauth = await anonymous.GetAsync("/api/booking/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        var owner = Guid.NewGuid();
        using var ownerClient = await ClientAsync(factory, owner);
        using var otherClient = await ClientAsync(factory, Guid.NewGuid());

        // Owner thấy danh sách rỗng của mình; tài khoản khác cũng rỗng — không lộ của nhau.
        using var ownerList = await ownerClient.GetAsync("/api/booking/orders");
        Assert.Equal(HttpStatusCode.OK, ownerList.StatusCode);
        using var ownerBody = JsonDocument.Parse(await ownerList.Content.ReadAsStringAsync());
        Assert.Equal(0, ownerBody.RootElement.GetProperty("totalCount").GetInt64());

        using var otherList = await otherClient.GetAsync("/api/booking/orders");
        Assert.Equal(HttpStatusCode.OK, otherList.StatusCode);

        // Order của người khác trả 404 giống hệt order không tồn tại.
        using var foreign = await otherClient.GetAsync($"/api/booking/orders/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task AllSixBookingRoutes_CarryALimitPolicy()
    {
        await using var factory = LimitedFactory();
        var endpoints = factory.Services
            .GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>()
            .Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/booking", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        var expected = new[]
        {
            "POST:/api/booking/holds",
            "GET:/api/booking/holds/{id:guid}",
            "DELETE:/api/booking/holds/{id:guid}",
            "POST:/api/booking/orders",
            "GET:/api/booking/orders",
            "GET:/api/booking/orders/{id:guid}"
        };

        var actual = endpoints
            .Select(e => $"{string.Join(",", e.Metadata
                .GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods ?? [])}:{e.RoutePattern.RawText}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal).ToArray(), actual);

        // Cả 6 route đều phải gắn policy, không route nào trần.
        foreach (var endpoint in endpoints)
        {
            var policy = endpoint.Metadata
                .GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName;
            Assert.False(string.IsNullOrEmpty(policy),
                $"{endpoint.RoutePattern.RawText} chưa gắn rate limit policy.");
        }
    }
}
