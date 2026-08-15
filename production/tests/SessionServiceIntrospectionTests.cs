using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ticketing.Api.Services;
using Ticketing.Api;
using System.Text.Json;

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
        var tokenResponse = JsonSerializer.Serialize(new {
            access_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSIsIm5hbWUiOiJKb2huIERvZSJ9.signature",
            refresh_token = "refresh-123",
            id_token = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyMSIsInByZWZlcnJlZF91c2VybmFtZSI6Implb2giLCJyb2xlcyI6WyJjdXN0b21lciJdfQ.signature",
            expires_in = 3600
        });

        var introspectResponse = JsonSerializer.Serialize(new { active = true });

        var services = new ServiceCollection();
        services.AddDataProtection();
        var multiHandler = new MultiResponseHandler(new[] { tokenResponse, introspectResponse });
        services.AddHttpClient("oidc")
            .ConfigurePrimaryHttpMessageHandler(() => multiHandler)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri("http://localhost/"));

        services.AddSingleton(new JwtOptions { Authority = "http://localhost/realms/test", Audience = "ticketing-api", RequireHttpsMetadata = false, ClientId = "spa", ClientSecret = "s3cr3t" });
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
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
}
