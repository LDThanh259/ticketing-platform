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
    /// </summary>
    public static WebApplicationFactory<Program> UseInMemoryIdentity(this WebApplicationFactory<Program> factory)
        => factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Postgres", ""));
    /// <summary>
    /// Seeds an OIDC session into the app's session store (InMemory in tests) and
    /// returns the opaque cookie secret that authenticates the request via
    /// SessionAuthenticationMiddleware.
    /// </summary>
    public static async Task<string> CreateOidcSessionAsync(WebApplicationFactory<Program> factory, Guid? userId = null)
    {
        var store = factory.Services.GetRequiredService<ISessionStore>();
        var secret = SessionTokenGenerator.NewSecret();
        var session = new SessionData
        {
            SessionId = secret,
            UserId = userId ?? Guid.NewGuid(),
            ExternalSubject = "11111111-1111-1111-1111-111111111111",
            AuthStrength = "oidc",
            IdToken = BuildIdToken(),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        await store.SaveAsync(session);
        return secret;
    }

    private static string BuildIdToken()
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            sub = "11111111-1111-1111-1111-111111111111",
            preferred_username = "joe",
            roles = new[] { "customer" }
        });
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJub25lIn0.{encoded}.";
    }
}

