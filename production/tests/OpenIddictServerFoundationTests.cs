using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenIddict.Abstractions;
using Ticketing.Core.Resources;
using Ticketing.Api;
using Ticketing.Identity;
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

    [Fact]
    public async Task Authorization_RejectsMissingPkce()
    {
        using var client = TestFactory().CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/connect/authorize?client_id=ticketing-bff&response_type=code&redirect_uri=http%3A%2F%2Flocalhost%3A5173%2Fauth%2Fcallback&scope=openid%20profile");

        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Token_RejectsPasswordGrant()
    {
        using var client = TestFactory().CreateClient();
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = "joe",
            ["password"] = "secret"
        });

        using var response = await client.PostAsync("/connect/token", body);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_IncludesAuthServerConfig()
    {
        var report = await TestFactory().Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Contains(report.Entries, entry => entry.Key == "auth-server-config-ready");
    }

    [Fact]
    public void Production_RejectsHttpIssuer()
    {
        var services = new ServiceCollection();
        var config = Config(new Dictionary<string, string?>
        {
            ["Jwt:Authority"] = "http://localhost:8080/realms/ticket-dev",
            ["AuthServer:Issuer"] = "http://localhost:5000/",
            ["AuthServer:SigningCertificatePath"] = "auth.pfx",
            ["AuthServer:DataProtectionKeyPath"] = "keys"
        });

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddIdentityModule(config, "Production"));

        Assert.Contains("HTTPS", ex.Message);
    }

    [Fact]
    public void Production_RequiresDataProtectionKeyPath()
    {
        var services = new ServiceCollection();
        var config = Config(new Dictionary<string, string?>
        {
            ["Jwt:Authority"] = "http://localhost:8080/realms/ticket-dev",
            ["AuthServer:Issuer"] = "https://auth.local/",
            ["AuthServer:SigningCertificatePath"] = "auth.pfx"
        });

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddIdentityModule(config, "Production"));

        Assert.Contains("DataProtectionKeyPath", ex.Message);
    }

    [Fact]
    public void SeedDescriptors_AreLeastPrivilegeAndUnique()
    {
        var descriptors = Program.BuildOpenIddictApplicationDescriptors(Config([]));

        Assert.Equal(3, descriptors.Select(x => x.ClientId).Distinct().Count());
        var cli = Assert.Single(descriptors, x => x.ClientId == "ticketbox-pipeline");
        Assert.Equal(OpenIddictConstants.ClientTypes.Public, cli.ClientType);
        Assert.Null(cli.ClientSecret);
        Assert.Equal(new Uri("http://127.0.0.1:48763/callback"), Assert.Single(cli.RedirectUris));
        Assert.Contains(OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange, cli.Requirements);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.RefreshToken, cli.Permissions);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, cli.Permissions);

        var bff = Assert.Single(descriptors, x => x.ClientId == "ticketing-bff");
        Assert.Contains(OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange, bff.Requirements);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, bff.Permissions);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.Password, bff.Permissions);

        var machine = Assert.Single(descriptors, x => x.ClientId == "ticketing-machine-test");
        Assert.Contains(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, machine.Permissions);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode, machine.Permissions);
        Assert.DoesNotContain(OpenIddictConstants.Permissions.Scopes.Email, machine.Permissions);
        var internalSendScopePermission = OpenIddictConstants.Permissions.Prefixes.Scope
            + NotificationPermissions.InternalSend;
        Assert.DoesNotContain(internalSendScopePermission, machine.Permissions);
        Assert.DoesNotContain(internalSendScopePermission, bff.Permissions);

        Assert.Contains(
            Program.BuildOpenIddictScopeDescriptors(),
            scope => scope.Name == NotificationPermissions.InternalSend
                     && scope.Resources.Contains("ticketing-api"));
    }

    [Fact]
    public void NotificationServiceCredential_IsCreatedOnlyWithConfiguredSecretAndGetsInternalScope()
    {
        var withoutSecret = Program.BuildOpenIddictApplicationDescriptors(Config([]));
        Assert.DoesNotContain(withoutSecret, app => app.ClientId == "ticketing-notification-service");

        var withSecret = Program.BuildOpenIddictApplicationDescriptors(Config(new()
        {
            ["AuthServer:NotificationServiceClientSecret"] = "configured-secret"
        }));
        var service = Assert.Single(withSecret, app => app.ClientId == "ticketing-notification-service");

        Assert.Contains(OpenIddictConstants.Permissions.GrantTypes.ClientCredentials, service.Permissions);
        Assert.Contains(
            OpenIddictConstants.Permissions.Prefixes.Scope + NotificationPermissions.InternalSend,
            service.Permissions);
    }

    [Fact]
    public async Task NotificationInternalPolicy_RequiresDedicatedScope()
    {
        var authorization = TestFactory().Services.GetRequiredService<IAuthorizationService>();
        var servicePrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("scope", NotificationPermissions.InternalSend)], "test"));
        var adminWithoutScope = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "admin")], "test"));

        Assert.True((await authorization.AuthorizeAsync(
            servicePrincipal, resource: null, "NotificationInternalSend")).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(
            adminWithoutScope, resource: null, "NotificationInternalSend")).Succeeded);
    }

    [Fact]
    public void SeedDescriptors_UseOnlyConfiguredCallbackAndLogoutUris()
    {
        var descriptors = Program.BuildOpenIddictApplicationDescriptors(Config(new()
        {
            ["AuthServer:AllowedRedirectUris:0"] = "https://tickets.example/auth/callback",
            ["AuthServer:AllowedPostLogoutRedirectUris:0"] = "https://tickets.example/"
        }));
        var bff = Assert.Single(descriptors, x => x.ClientId == "ticketing-bff");

        Assert.Equal(new Uri("https://tickets.example/auth/callback"), Assert.Single(bff.RedirectUris));
        Assert.Equal(new Uri("https://tickets.example/"), Assert.Single(bff.PostLogoutRedirectUris));
    }

    [Theory]
    [InlineData("/auth/callback")]
    [InlineData("http://tickets.example/auth/callback")]
    [InlineData("https://*.example/auth/callback")]
    [InlineData("https://tickets.example/auth/callback#fragment")]
    [InlineData("https://user:password@tickets.example/auth/callback")]
    public void Production_RejectsUnsafeCallbackAndLogoutUris(string value)
    {
        Assert.Throws<InvalidOperationException>(() => new AuthServerOptions
        {
            AllowedRedirectUris = [value]
        }.ValidateRedirectUris(false));
        Assert.Throws<InvalidOperationException>(() => new AuthServerOptions
        {
            AllowedRedirectUris = ["https://tickets.example/auth/callback"],
            AllowedPostLogoutRedirectUris = [value]
        }.ValidateRedirectUris(false));
    }

    [Fact]
    public void RedirectConfiguration_RequiresCallbacksButLogoutIsOptional()
    {
        Assert.Throws<InvalidOperationException>(() => new AuthServerOptions().ValidateRedirectUris(false));
        new AuthServerOptions { AllowedRedirectUris = ["https://tickets.example/auth/callback"] }
            .ValidateRedirectUris(false);
        new AuthServerOptions { AllowedRedirectUris = ["http://localhost:3000/auth/callback"] }
            .ValidateRedirectUris(true);
    }

    [Fact]
    public async Task SeedCreateIfMissing_DoesNotDuplicateExistingClient()
    {
        var createCalls = 0;

        var created = await Program.CreateIfMissingAsync(
            "ticketing-bff",
            _ => ValueTask.FromResult<object?>(new object()),
            () =>
            {
                createCalls++;
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.False(created);
        Assert.Equal(0, createCalls);
    }

    private WebApplicationFactory<Program> TestFactory() => _factory
        .UseInMemoryIdentity()
        .WithWebHostBuilder(builder => builder.UseSetting("ASPNETCORE_ENVIRONMENT", "Development"));

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
