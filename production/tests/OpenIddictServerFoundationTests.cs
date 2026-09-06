using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Ticketing.Api;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OpenIddictServerFoundationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public OpenIddictServerFoundationTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Discovery_ExposesConfiguredEndpointsAndPkce()
    {
        using var client = TestFactory().CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/.well-known/openid-configuration"));
        var root = document.RootElement;

        Assert.Equal("http://localhost:5000/", root.GetProperty("issuer").GetString());
        Assert.Equal("http://localhost/connect/authorize", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("http://localhost/connect/token", root.GetProperty("token_endpoint").GetString());
        Assert.Contains("S256", root.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("password", root.GetProperty("grant_types_supported").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Jwks_ContainsSigningKey()
    {
        using var client = TestFactory().CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/.well-known/jwks"));

        Assert.NotEmpty(document.RootElement.GetProperty("keys").EnumerateArray());
    }

    private WebApplicationFactory<Program> TestFactory() => _factory
        .UseInMemoryIdentity()
        .WithWebHostBuilder(builder => builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"));
}
