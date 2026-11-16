using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class SessionPermissionScopeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid OrganizationId = Guid.Parse("3a7f2b06-51df-447d-8332-69b3cce7ef78");
    private readonly WebApplicationFactory<Program> _factory;

    public SessionPermissionScopeTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Session_ExcludesOrganizationPermissionsWithoutContext_AndIncludesThemForActiveMember()
    {
        var factory = _factory.UseInMemoryIdentity();
        var userId = Guid.NewGuid();
        await SeedOrganizerAsync(factory, userId, OrganizationId);
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, userId, roles: ["organizer"]);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

        var withoutOrganization = await GetSessionAsync(client, secret);
        Assert.Contains("identity.organizations.manage.global", withoutOrganization);
        Assert.DoesNotContain("identity.roles.manage.org", withoutOrganization);
        Assert.DoesNotContain("catalog.events.create", withoutOrganization);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
        request.Headers.Add("Cookie", $"ticketing_session={secret}");
        request.Headers.Add("X-Organization-Id", OrganizationId.ToString());
        var withOrganization = await ReadPermissionsAsync(await client.SendAsync(request));
        Assert.Contains("identity.organizations.manage.global", withOrganization);
        Assert.Contains("catalog.events.create", withOrganization);
        Assert.Contains("catalog.events.read.own", withOrganization);
    }

    private static async Task<HashSet<string>> GetSessionAsync(HttpClient client, string secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/session");
        request.Headers.Add("Cookie", $"ticketing_session={secret}");
        return await ReadPermissionsAsync(await client.SendAsync(request));
    }

    private static async Task<HashSet<string>> ReadPermissionsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = document.RootElement.GetProperty("data");
        return data.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
    }

    private static async Task SeedOrganizerAsync(WebApplicationFactory<Program> factory, Guid userId, Guid organizationId)
    {
        var users = factory.Services.GetRequiredService<InMemoryUserStore>();
        users.Seed(userId, "active", externalSubject: userId.ToString());
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        store.Organizations[organizationId] = ("orgLegalname", "orglegalname", "active");
        var membership = factory.Services.GetRequiredService<IOrganizationMembershipService>();

        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        var globalPermission = await permissions.GetByKeyAsync("identity.organizations.manage.global")
            ?? await permissions.CreateAsync(new CreatePermissionRequest(
                "identity.organizations.manage.global", "identity", "global"));
        var globalAdmin = await roles.CreateAsync(new CreateRoleRequest($"admin-{Guid.NewGuid():N}", null, "global"));
        await roles.AddPermissionAsync(globalAdmin.Id, globalPermission.Id);
        await userRoles.AssignAsync(userId, globalAdmin.Id, null, null);
        await membership.AddMemberAsync(organizationId, new AddOrganizationMemberRequest(userId), userId);

        var role = await roles.CreateAsync(new CreateRoleRequest($"organizer-{Guid.NewGuid():N}", null, "organization"));
        foreach (var key in new[] { "catalog.events.create", "catalog.events.read.own" })
        {
            var permission = await permissions.GetByKeyAsync(key)
                ?? await permissions.CreateAsync(new CreatePermissionRequest(key, "catalog", "organization"));
            await roles.AddPermissionAsync(role.Id, permission.Id);
        }
        var manage = await permissions.GetByKeyAsync("identity.roles.manage.org")
            ?? await permissions.CreateAsync(new CreatePermissionRequest("identity.roles.manage.org", "identity", "organization"));
        await roles.AddPermissionAsync(role.Id, manage.Id);
        await userRoles.AssignAsync(userId, role.Id, organizationId, null);
    }
}
