using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ticketing.Api.Services;
using Ticketing.Api;
using System.Text.Json;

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
        var tokenResponse = JsonSerializer.Serialize(new {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSIsIm5hbWUiOiJKb2huIERvZSJ9.signature",
            refresh_token = "refresh-123",
            id_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSIsInByZWZlcnJlZF91c2VybmFtZSI6Implb2giLCJyb2xlcyI6WyJjdXN0b21lciJdfQ.signature",
            expires_in = 3600
        });

        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => new FakeHandler(tokenResponse))
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<SessionService>();
        var sp = services.BuildServiceProvider();
        var svc = sp.GetRequiredService<SessionService>();

        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        Assert.False(string.IsNullOrEmpty(session.SessionId));
        Assert.Equal("refresh-123", session.RefreshToken);
        Assert.NotNull(session.IdToken);
        Assert.Equal("oidc", session.AuthStrength);

        var loaded = await svc.GetSessionAsync(session.SessionId);
        Assert.NotNull(loaded);

        var principal = svc.GetPrincipalFromSession(session);
        Assert.NotNull(principal);
        var name = principal.FindFirst("preferred_username") ?? principal.FindFirst("name");
        Assert.NotNull(name);
    }

    [Fact]
    public async Task CreateGuestSession_IsIsolatedWithoutOrganizerRole()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc");
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<SessionService>();
        var sp = services.BuildServiceProvider();
        var svc = sp.GetRequiredService<SessionService>();

        var guest = await svc.CreateGuestSessionAsync();
        Assert.Equal("guest", guest.AuthStrength);
        Assert.NotNull(guest.GuestId);

        var principal = svc.GetPrincipalFromSession(guest);
        Assert.NotNull(principal);
        Assert.False(principal.Identity?.IsAuthenticated ?? true);
        Assert.DoesNotContain(principal.Claims, c =>
            (c.Type == "roles" || c.Type == ClaimTypes.Role) &&
            (c.Value == "organizer" || c.Value == "admin"));
    }
}
