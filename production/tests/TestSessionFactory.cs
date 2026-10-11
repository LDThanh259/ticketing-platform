using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Api.Tests;

internal static class TestSessionFactory
{
    /// <summary>
    /// Trả về factory dùng Identity/Media/Notification/Catalog ở chế độ InMemory
    /// (xóa ConnectionStrings:Postgres) — cần cho các test WebApplicationFactory
    /// resolve InMemoryUserStore / InMemoryRbacStore / InMemorySessionStore v.v.
    ///
    /// Đồng thời khai báo test server (loopback) là reverse proxy tin cậy: các test
    /// mô phỏng nginx bằng cách gửi X-Forwarded-For và dựa vào IP ảo đó để tách
    /// ngân sách rate limit. Môi trường thật KHÔNG có mặc định này — xem
    /// ReverseProxy trong appsettings.json.
    /// </summary>
    public static WebApplicationFactory<Program> UseInMemoryIdentity(this WebApplicationFactory<Program> factory)
        => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            // Bootstrap the in-memory auth schema and seed the OpenIddict BFF client.
            // CI disables PostgreSQL startup migrations globally, so make this test-only
            // in-memory bootstrap explicit for WebApplicationFactory tests.
            builder.UseSetting("Migrations:ApplyOnStartup", "true");
            builder.UseSetting("ReverseProxy:KnownProxies:0", "127.0.0.1");
            builder.UseSetting("ReverseProxy:KnownProxies:1", "::1");
        });

    /// <summary>
    /// Seeds an OIDC session into the app's session store (InMemory in tests) and
    /// returns the opaque cookie secret that authenticates the request via
    /// SessionAuthenticationMiddleware. ID token có roles=[customer] và KHÔNG có
    /// acr/amr — tức session KHÔNG có bằng chứng MFA (dùng cho test negative MFA).
    /// </summary>
    public static Task<string> CreateOidcSessionAsync(WebApplicationFactory<Program> factory, Guid? userId = null)
        => CreateSessionAsync(factory, userId, BuildPayload(
            roles: ["customer"], acr: null, amr: null));

    /// <summary>
    /// Seeds an OIDC session có bằng chứng xác thực mạnh: id_token chứa acr="phr"
    /// (hoặc theo tham số) và amr chứa "mfa". Dùng cho actor endpoint đặc quyền
    /// khi policy "PrivilegedMfa" bật. roles mặc định = admin.
    /// </summary>
    public static Task<string> CreateMfaOidcSessionAsync(
        WebApplicationFactory<Program> factory,
        Guid? userId = null,
        string[]? roles = null,
        string? acr = "phr",
        string[]? amr = null)
        => CreateSessionAsync(factory, userId, BuildPayload(
            roles: roles ?? ["admin"],
            acr: acr,
            amr: amr ?? ["mfa", "pwd"]));

    /// <summary>Session OIDC với id_token tự chọn (payload thô) — dùng test edge acr/amr.</summary>
    public static Task<string> CreateSessionWithIdTokenAsync(
        WebApplicationFactory<Program> factory,
        Guid? userId = null,
        Dictionary<string, object?>? payload = null)
        => CreateSessionAsync(factory, userId, payload ?? BuildPayload(roles: ["customer"], acr: null, amr: null));

    private static async Task<string> CreateSessionAsync(
        WebApplicationFactory<Program> factory,
        Guid? userId,
        Dictionary<string, object?> payload)
    {
        var store = factory.Services.GetRequiredService<ISessionStore>();
        var secret = SessionTokenGenerator.NewSecret();
        var session = new SessionData
        {
            SessionId = secret,
            UserId = userId ?? Guid.NewGuid(),
            ExternalSubject = ExternalSubject,
            AuthStrength = "oidc",
            IdToken = BuildIdToken(payload),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        await store.SaveAsync(session);
        return secret;
    }

    private const string ExternalSubject = "11111111-1111-1111-1111-111111111111";

    private static Dictionary<string, object?> BuildPayload(string[] roles, string? acr, string[]? amr)
    {
        var payload = new Dictionary<string, object?>
        {
            ["sub"] = ExternalSubject,
            ["preferred_username"] = "joe",
            ["roles"] = roles
        };
        if (acr is not null)
        {
            payload["acr"] = acr;
        }

        if (amr is not null)
        {
            payload["amr"] = amr;
        }

        return payload;
    }

    private static string BuildIdToken(Dictionary<string, object?> payload)
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJub25lIn0.{encoded}.";
    }
}
