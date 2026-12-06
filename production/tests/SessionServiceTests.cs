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
    public List<(string Method, string Path, Dictionary<string, string> Form)> Requests { get; } = [];

    public FakeHandler(string response) => _response = response;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var content = request.RequestUri?.AbsolutePath.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal) == true
            ? Metadata()
            : _response;
        Requests.Add((request.Method.Method, request.RequestUri?.AbsolutePath ?? "", await ReadFormAsync(request, cancellationToken)));
        var msg = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) };
        return msg;
    }

    private static string Metadata() => JsonSerializer.Serialize(new
    {
        token_endpoint = "http://localhost/connect/token",
        revocation_endpoint = "http://localhost/connect/revocation"
    });

    private static async Task<Dictionary<string, string>> ReadFormAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is null)
        {
            return [];
        }

        var body = await request.Content.ReadAsStringAsync(cancellationToken);
        return body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(
                parts => Uri.UnescapeDataString(parts[0].Replace('+', ' ')),
                parts => parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "");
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
    public async Task SessionLifecycle_UsesOpenIddictDiscoveryAndBffClient()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSJ9.signature",
            refresh_token = "refresh-123",
            id_token = BuildIdToken("user1"),
            expires_in = 3600
        });

        var svc = BuildSessionService(tokenResponse, out var handler);
        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        await svc.RefreshSessionAsync(session.SessionId);
        await svc.RevokeSessionAsync(session.SessionId);

        Assert.Contains(handler.Requests, r => r.Path == "/.well-known/openid-configuration");
        Assert.Contains(handler.Requests, r => r.Path == "/connect/token"
            && r.Form["grant_type"] == "authorization_code"
            && r.Form["client_id"] == "ticketing-bff"
            && r.Form["client_secret"] == "bff-secret"
            && r.Form["code_verifier"] == "verifier-1");
        Assert.Contains(handler.Requests, r => r.Path == "/connect/token"
            && r.Form["grant_type"] == "refresh_token"
            && r.Form["client_id"] == "ticketing-bff");
        Assert.Contains(handler.Requests, r => r.Path == "/connect/revocation"
            && r.Form["token_type_hint"] == "refresh_token"
            && r.Form["client_id"] == "ticketing-bff");
        Assert.DoesNotContain(handler.Requests, r => r.Path.Contains("protocol/openid-connect", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExchangeCodeForSession_HttpBackchannel_IsRejectedBeforeTokenExchange()
    {
        var svc = BuildProductionSessionService("http://backend:8080/", out var handler);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            svc.ExchangeCodeForSessionAsync("code-1", ProductionIssuer + "auth/callback", "verifier-1"));

        Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(new Uri("http://backend:8080/.well-known/openid-configuration"), request.Uri);
    }

    [Fact]
    public async Task SessionLifecycle_PublicHttpsBackchannel_PreservesHttpsForAllProtocolRequests()
    {
        var svc = BuildProductionSessionService(ProductionIssuer, out var handler);

        var session = await svc.ExchangeCodeForSessionAsync(
            "code-1", ProductionIssuer + "auth/callback", "verifier-1");
        var refreshed = await svc.RefreshSessionAsync(session.SessionId);
        Assert.NotNull(refreshed);
        Assert.Equal("user1", refreshed.ExternalSubject);
        Assert.True(await svc.RevokeSessionAsync(session.SessionId));
        Assert.Null(await svc.GetSessionAsync(session.SessionId));

        Assert.Equal(new[]
        {
            (HttpMethod.Get, new Uri(ProductionIssuer + ".well-known/openid-configuration")),
            (HttpMethod.Post, new Uri(ProductionIssuer + "connect/token")),
            (HttpMethod.Get, new Uri(ProductionIssuer + ".well-known/openid-configuration")),
            (HttpMethod.Post, new Uri(ProductionIssuer + "connect/token")),
            (HttpMethod.Get, new Uri(ProductionIssuer + ".well-known/openid-configuration")),
            (HttpMethod.Post, new Uri(ProductionIssuer + "connect/revocation"))
        }, handler.Requests);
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
        => BuildSessionService(tokenResponse, out _);

    private const string ProductionIssuer = "https://tickets.example.test/";

    private static SessionService BuildProductionSessionService(string internalIssuer, out HttpsOnlyOidcHandler handler)
    {
        var options = new AuthServerOptions { Issuer = ProductionIssuer, InternalIssuer = internalIssuer };
        handler = new HttpsOnlyOidcHandler();
        var capturedHandler = handler;
        var services = new ServiceCollection();
        services.AddDataProtection();
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => capturedHandler)
            .ConfigureHttpClient(client => client.BaseAddress = new Uri(options.InternalIssuer));
        services.AddSingleton(options);
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<IUserProvisioningService, InMemoryUserProvisioningService>();
        services.AddSingleton<IUserStatusService, InMemoryUserStatusService>();
        services.AddSingleton<SessionService>();
        return services.BuildServiceProvider().GetRequiredService<SessionService>();
    }

    private sealed class HttpsOnlyOidcHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add((request.Method, uri));
            // Model the production OpenIddict transport guard, including discovery.
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":"invalid_request","error_description":"HTTPS is required."}""")
                });
            }

            var response = uri.AbsolutePath == "/.well-known/openid-configuration"
                ? JsonSerializer.Serialize(new
                {
                    issuer = ProductionIssuer,
                    token_endpoint = ProductionIssuer + "connect/token",
                    revocation_endpoint = ProductionIssuer + "connect/revocation"
                })
                : JsonSerializer.Serialize(new
                {
                    access_token = BuildIdToken("user1"),
                    id_token = BuildIdToken("user1"),
                    refresh_token = "refresh-123",
                    expires_in = 3600
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response)
            });
        }
    }

    private static SessionService BuildSessionService(string tokenResponse, out FakeHandler handler)
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        handler = new FakeHandler(tokenResponse);
        var capturedHandler = handler;
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => capturedHandler)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));
        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false });
        services.AddSingleton(new AuthServerOptions { Issuer = "http://localhost/", BffClientSecret = "bff-secret" });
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
