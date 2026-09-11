using System.Net;
using System.Text;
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

    private async Task<HttpClient> CreateClientWithCsrfAsync()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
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
