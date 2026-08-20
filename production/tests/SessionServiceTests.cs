using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class FakeHandler : HttpMessageHandler
{
    private readonly string _response;
    public FakeHandler(string response) => _response = response;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var msg = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_response) };
        return Task.FromResult(msg);
    }
}

public class SessionServiceTests
{
    [Fact]
    public async Task ExchangeCodeForSession_ParsesTokenResponse()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSIsIm5hbWUiOiJKb2huIERvZSJ9.signature",
            refresh_token = "refresh-123",
            id_token = BuildIdToken("user1"),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse);
        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        Assert.False(string.IsNullOrEmpty(session.SessionId));
        Assert.Equal("refresh-123", session.RefreshToken);
        Assert.NotNull(session.IdToken);
        Assert.Equal("oidc", session.AuthStrength);
        Assert.Equal("user1", session.ExternalSubject);

        var loaded = await svc.GetSessionAsync(session.SessionId);
        Assert.NotNull(loaded);
        Assert.Equal("user1", loaded.ExternalSubject);

        var principal = svc.GetPrincipalFromSession(session);
        Assert.NotNull(principal);
        Assert.NotNull(session.UserId);
        Assert.Equal(session.UserId.Value.ToString(), principal.FindFirstValue("sub"));
        Assert.Equal("user1", principal.FindFirstValue("external_subject"));
        var name = principal.FindFirst("preferred_username") ?? principal.FindFirst("name");
        Assert.NotNull(name);
    }

    [Fact]
    public async Task ExchangeCodeForSession_RejectsTokenWithoutSubject()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJwcmVmZXJyZWRfdXNlcm5hbWUiOiJqb2UifQ.signature",
            refresh_token = "refresh-123",
            id_token = BuildTokenWithoutSubject(),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1"));
    }

    [Fact]
    public async Task RefreshSession_PreservesExternalSubject()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSJ9.signature",
            refresh_token = "refresh-123",
            id_token = BuildIdToken("user1"),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse);
        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");

        var refreshed = await svc.RefreshSessionAsync(session.SessionId);
        Assert.NotNull(refreshed);
        Assert.Equal("user1", refreshed.ExternalSubject);

        var loaded = await svc.GetSessionAsync(session.SessionId);
        Assert.NotNull(loaded);
        Assert.Equal("user1", loaded.ExternalSubject);
    }

    [Fact]
    public async Task CreateGuestSession_IsIsolatedWithoutOrganizerRole()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "a",
            id_token = BuildIdToken("guest"),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse);
        var guest = await svc.CreateGuestSessionAsync();
        Assert.Equal("guest", guest.AuthStrength);
        Assert.NotNull(guest.GuestId);

        var principal = svc.GetPrincipalFromSession(guest);
        Assert.NotNull(principal);
        Assert.False(principal.Identity?.IsAuthenticated ?? true);
        Assert.DoesNotContain(principal.Claims, c =>
            (c.Type == "roles" || c.Type == System.Security.Claims.ClaimTypes.Role) &&
            (c.Value == "organizer" || c.Value == "admin"));
    }

    [Fact]
    public async Task GetSession_WithUnknownOrMalformedCookieValue_ReturnsNull()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "a",
            id_token = BuildIdToken("user1"),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse);
        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");

        Assert.Null(await svc.GetSessionAsync("not-a-guid-and-not-a-stored-secret"));
        Assert.Null(await svc.GetSessionAsync(""));
        Assert.NotNull(await svc.GetSessionAsync(session.SessionId));
    }

    private static SessionService BuildSessionService(string tokenResponse)
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(tokenResponse))
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<IUserProvisioningService, InMemoryUserProvisioningService>();
        services.AddSingleton<IUserStatusService, InMemoryUserStatusService>();
        services.AddSingleton<SessionService>();
        return services.BuildServiceProvider().GetRequiredService<SessionService>();
    }

    private static string BuildIdToken(string sub) =>
        BuildToken(new { sub, preferred_username = "joe", roles = new[] { "customer" } });

    private static string BuildTokenWithoutSubject() =>
        BuildToken(new { preferred_username = "joe" });

    private static string BuildToken(object payload)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.{encoded}.signature";
    }
}
