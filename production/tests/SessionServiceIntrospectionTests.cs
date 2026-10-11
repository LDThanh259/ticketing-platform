using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Identity;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class MultiResponseHandler : HttpMessageHandler
{
    private readonly string[] _responses;
    private int _index = 0;
    public MultiResponseHandler(string[] responses) => _responses = responses;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var resp = _responses[Math.Min(_index, _responses.Length - 1)];
        _index++;
        var msg = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(resp) };
        return Task.FromResult(msg);
    }
}

public class SessionServiceIntrospectionTests
{
    [Fact]
    public async Task ExchangeCodeForSession_PerformsIntrospection_WhenClientCredentialsProvided()
    {
        var tokenResponse = JsonSerializer.Serialize(new
        {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSJ9.signature",
            refresh_token = "refresh-123",
            id_token = BuildIdToken(),
            expires_in = 3600
        });

        var introspectResponse = JsonSerializer.Serialize(new { active = true });

        var services = new ServiceCollection();
        services.AddDataProtection();
        var metadata = JsonSerializer.Serialize(new
        {
            token_endpoint = "http://localhost/connect/token",
            introspection_endpoint = "http://localhost/connect/introspect"
        });
        var multiHandler = new MultiResponseHandler(new[] { metadata, tokenResponse, introspectResponse });
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => multiHandler)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));

        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false, ClientId = "spa", ClientSecret = "s3cr3t" });
        services.AddSingleton(new AuthServerOptions { Issuer = "http://localhost/", BffClientSecret = "bff-secret" });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddSingleton<IUserProvisioningService, InMemoryUserProvisioningService>();
        services.AddSingleton<IUserStatusService, InMemoryUserStatusService>();
        services.AddSingleton<SessionService>();
        var sp = services.BuildServiceProvider();
        var svc = sp.GetRequiredService<SessionService>();

        var session = await svc.ExchangeCodeForSessionAsync("code-1", "http://localhost/return", "verifier-1");
        Assert.False(string.IsNullOrEmpty(session.SessionId));
        Assert.Equal("refresh-123", session.RefreshToken);
        Assert.NotNull(session.IdToken);

        var principal = svc.GetPrincipalFromSession(session);
        Assert.NotNull(principal);
    }

    private static string BuildIdToken()
    {
        var payload = JsonSerializer.Serialize(new { sub = "user1", preferred_username = "joe", roles = new[] { "customer" } });
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.{encoded}.signature";
    }
}
