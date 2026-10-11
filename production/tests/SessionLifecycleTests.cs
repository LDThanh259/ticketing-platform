using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class SessionLifecycleTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SessionLifecycleTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Fact]
    public async Task DisabledUser_CannotRefresh_AndSessionIsRevoked()
    {
        var factory = _factory.UseInMemoryIdentity();
        var client = factory.CreateClient();
        var (secret, userId) = await SeedOidcSessionAsync(factory);

        var status = factory.Services.GetRequiredService<IUserStatusService>();
        ((InMemoryUserStatusService)status).Seed(userId, "disabled");

        AddSessionAndCsrf(client, secret);
        var res = await client.PostAsync("/api/v1/session/refresh", null);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var store = factory.Services.GetRequiredService<ISessionStore>();
        Assert.Null(await store.GetAsync(secret));
    }

    [Fact]
    public async Task BannedUser_AfterRefreshAttempt_IsTreatedAsAnonymous()
    {
        var factory = _factory.UseInMemoryIdentity();
        var client = factory.CreateClient();
        var (secret, userId) = await SeedOidcSessionAsync(factory);

        var status = factory.Services.GetRequiredService<IUserStatusService>();
        ((InMemoryUserStatusService)status).Seed(userId, "banned");

        AddSessionAndCsrf(client, secret);
        var refresh = await client.PostAsync("/api/v1/session/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        var sessionRes = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, sessionRes.StatusCode);
    }

    private async Task<(string secret, Guid userId)> SeedOidcSessionAsync(WebApplicationFactory<Program> factory)
    {
        var secret = SessionTokenGenerator.NewSecret();
        var userId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<ISessionStore>();
        await store.SaveAsync(new SessionData
        {
            SessionId = secret,
            UserId = userId,
            ExternalSubject = userId.ToString(),
            AuthStrength = "oidc",
            IdToken = BuildIdToken(userId),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        return (secret, userId);
    }

    private static void AddSessionAndCsrf(HttpClient client, string secret)
    {
        const string csrf = "test-csrf";
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);
    }

    private static string BuildIdToken(Guid sub)
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new { sub = sub.ToString("n"), preferred_username = "joe" });
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.{encoded}.";
    }
}
