using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Api.Tests;

internal static class TestSessionFactory
{
    /// <summary>
    /// Seeds an OIDC session into the app's session store (InMemory in tests) and
    /// returns the opaque cookie secret that authenticates the request via
    /// SessionAuthenticationMiddleware.
    /// </summary>
    public static async Task<string> CreateOidcSessionAsync(WebApplicationFactory<Program> factory)
    {
        var store = factory.Services.GetRequiredService<ISessionStore>();
        var secret = SessionTokenGenerator.NewSecret();
        var session = new SessionData
        {
            SessionId = secret,
            UserId = Guid.NewGuid(),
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

