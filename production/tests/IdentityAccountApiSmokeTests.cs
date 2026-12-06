using System.Net;
using System.Text;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class IdentityAccountApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public IdentityAccountApiSmokeTests(WebApplicationFactory<Program> factory) =>
        _factory = factory
            .UseInMemoryIdentity()
            .WithWebHostBuilder(builder => builder.UseSetting("ManualJsonFormatting", "false"));

    [Fact]
    public async Task Register_ReturnsAccepted()
    {
        using var client = await CreateClientWithCsrfAsync();

        using var request = JsonPost(
            "/api/v1/account/register",
            "{\"email\":\"api-register@example.test\",\"password\":\"P@ssw0rd!\",\"displayName\":\"API Register\",\"termsVersion\":\"terms-2026-09\"}");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.201");
        var response = await client.SendAsync(request);

        Assert.True(
            response.StatusCode == HttpStatusCode.Accepted,
            $"Expected 202 Accepted, got {(int)response.StatusCode} {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task ForgotPassword_ReturnsNeutralAcceptedForUnknownAccount()
    {
        using var client = await CreateClientWithCsrfAsync();

        using var request = JsonPost(
            "/api/v1/account/forgot-password",
            "{\"email\":\"missing@example.test\"}");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.202");
        var response = await client.SendAsync(request);

        Assert.True(
            response.StatusCode == HttpStatusCode.Accepted,
            $"Expected 202 Accepted, got {(int)response.StatusCode} {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task MfaLogin_ReturnsChallengeWithoutSigningIn_ThenRedeemsOnce(
        bool manualJson, bool requireForPrivilegedActions)
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ManualJsonFormatting", manualJson.ToString());
            builder.UseSetting("Identity:Mfa:Enabled", "true");
            builder.UseSetting("Identity:Mfa:RequireForPrivilegedActions", requireForPrivilegedActions.ToString());
        });
        using var client = await CreateClientWithCsrfAsync(factory);
        var accounts = (InMemoryAccountService)factory.Services.GetRequiredService<IAccountService>();
        var email = $"mfa-{Guid.NewGuid():N}@example.test";
        await accounts.RegisterAsync(new(email, "P@ssw0rd!", null, "terms"));
        var users = factory.Services.GetRequiredService<InMemoryUserStore>();
        var user = users.Users.Values.Single(u => u.Email == email);
        var confirmation = JsonSerializer.SerializeToElement(accounts.Outbox.Single());
        await accounts.ConfirmEmailAsync(new(user.Id, confirmation.GetProperty("token").GetString()!));
        await accounts.SetupMfaAsync(user.Id);
        await accounts.ConfirmMfaAsync(user.Id, accounts.CurrentMfaCode(user.Id));

        using var response = await client.PostAsJsonAsync("/api/v1/account/login", new
        {
            email, password = "P@ssw0rd!", continueUrl = "/account/security"
        });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var challenge = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = challenge.RootElement;
        Assert.True(root.GetProperty("success").GetBoolean());
        var data = root.GetProperty("data");
        Assert.True(data.GetProperty("mfaRequired").GetBoolean());
        Assert.Equal("/account/security", data.GetProperty("continueUrl").GetString());
        var challengeId = data.GetProperty("challengeId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(challengeId));
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies)
            && cookies.Any(c => c.StartsWith("ticketing_auth=") || c.StartsWith("ticketing_session=")));

        var verification = new { challengeId, code = accounts.CurrentMfaCode(user.Id) };
        using var verified = await client.PostAsJsonAsync("/api/v1/account/login/mfa", verification);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.Contains(verified.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ticketing_auth="));
        using var replay = await client.PostAsJsonAsync("/api/v1/account/login/mfa", verification);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccountAndSession_KeepCamelCaseEnvelopeAndStatus(bool manualJson)
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("ManualJsonFormatting", manualJson.ToString()));
        using var client = await CreateClientWithCsrfAsync(factory);
        using var register = await client.PostAsJsonAsync("/api/v1/account/register", new
        {
            email = $"contract-{Guid.NewGuid():N}@example.test", password = "P@ssw0rd!", termsVersion = "terms"
        });
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        using var accepted = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        Assert.True(accepted.RootElement.GetProperty("success").GetBoolean());
        Assert.True(accepted.RootElement.GetProperty("data").TryGetProperty("code", out _));
        Assert.False(accepted.RootElement.TryGetProperty("Data", out _));

        using var session = await client.GetAsync("/api/v1/session");
        using var payload = JsonDocument.Parse(await session.Content.ReadAsStringAsync());
        Assert.True(payload.RootElement.GetProperty("success").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("data").GetProperty("authenticated").GetBoolean());
        var sessionCookie = session.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ticketing_session=")).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", sessionCookie);
        using var refresh = await client.PostAsync("/api/v1/session/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var refreshed = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        Assert.True(refreshed.RootElement.GetProperty("data").GetProperty("refreshed").GetBoolean());

        var oidc = await TestSessionFactory.CreateOidcSessionAsync(factory);
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={oidc}");
        using var authenticated = await client.GetAsync("/api/v1/session");
        using var signedIn = JsonDocument.Parse(await authenticated.Content.ReadAsStringAsync());
        var sessionData = signedIn.RootElement.GetProperty("data");
        Assert.True(sessionData.GetProperty("authenticated").GetBoolean());
        Assert.Equal("oidc", sessionData.GetProperty("authStrength").GetString());
        Assert.Equal(JsonValueKind.Array, sessionData.GetProperty("roles").ValueKind);
        Assert.Equal(JsonValueKind.Array, sessionData.GetProperty("permissions").ValueKind);
        Assert.True(sessionData.GetProperty("expiresAt").TryGetDateTimeOffset(out _));
    }

    private Task<HttpClient> CreateClientWithCsrfAsync() => CreateClientWithCsrfAsync(_factory);

    private static async Task<HttpClient> CreateClientWithCsrfAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var cookie = csrfResponse.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        var csrf = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..cookie.IndexOf(';')]);
        client.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);
        return client;
    }

    private static HttpRequestMessage JsonPost(string path, string json) =>
        new(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
}
