using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class CatalogReviewPermissionSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private readonly WebApplicationFactory<Program> _factory;

    public CatalogReviewPermissionSmokeTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task ReviewEndpoint_Anonymous_Returns401()
    {
        var client = _factory.UseInMemoryIdentity().CreateClient();
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var cookie = csrfResponse.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';')[0])
            .First(value => value.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        var csrf = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Add("Cookie", $"XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);

        var response = await client.PostAsJsonAsync($"/api/catalog/events/{Guid.NewGuid()}/review", new { approve = true });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ReviewEndpoint_AuthenticatedWithoutPermission_Returns403()
    {
        var factory = _factory.UseInMemoryIdentity();
        var client = await CreateSessionClientAsync(factory);

        var response = await client.PostAsJsonAsync($"/api/catalog/events/{Guid.NewGuid()}/review", new { approve = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReviewEndpoint_GlobalPermissionGrantedToAnotherUser_IsDenied()
    {
        var factory = _factory.UseInMemoryIdentity();
        await SeedPermissionAsync(factory, "catalog.events.approve.global", Guid.NewGuid());
        factory.Services.GetRequiredService<InMemoryUserStore>()
            .Seed(ActorId, "active", externalSubject: ActorId.ToString());
        var client = await CreateSessionClientAsync(factory);

        var response = await client.PostAsJsonAsync($"/api/catalog/events/{Guid.NewGuid()}/review", new { approve = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OrganizerReadPermission_IsLimitedToAssignedOrganization()
    {
        var factory = _factory.UseInMemoryIdentity();
        var organizationA = Guid.NewGuid();
        var organizationB = Guid.NewGuid();
        await SeedOrganizationPermissionAsync(
            factory, ActorId, organizationA, "catalog.events.read.own");
        var client = await CreateSessionClientAsync(factory);

        client.DefaultRequestHeaders.Add("X-Organization-Id", organizationA.ToString());
        var allowed = await client.GetAsync("/api/catalog/events/mine");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        client.DefaultRequestHeaders.Remove("X-Organization-Id");
        client.DefaultRequestHeaders.Add("X-Organization-Id", organizationB.ToString());
        var denied = await client.GetAsync("/api/catalog/events/mine");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task ReviewEndpoint_WithGlobalPermission_Returns200()
    {
        var factory = _factory.UseInMemoryIdentity();
        await SeedPermissionAsync(factory, "catalog.events.approve.global");
        var eventId = await SeedPendingEventAsync(factory);
        var client = await CreateSessionClientAsync(factory);

        var response = await client.PostAsJsonAsync($"/api/catalog/events/{eventId}/review", new { approve = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = document.RootElement.TryGetProperty("data", out var lower)
            ? lower
            : document.RootElement.GetProperty("Data");
        Assert.Equal((int)EventStatus.Published, data.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task ReviewEndpoint_WithGlobalPermissionButWithoutMfa_Returns403()
    {
        var factory = _factory.UseInMemoryIdentity();
        await SeedPermissionAsync(factory, "catalog.events.approve.global");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateSessionWithIdTokenAsync(factory, ActorId,
            new Dictionary<string, object?>
            {
                ["sub"] = ActorId.ToString(),
                ["preferred_username"] = "joe",
                ["roles"] = new[] { "admin" }
            });
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var cookie = csrfResponse.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';')[0])
            .First(value => value.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        var csrf = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);

        var response = await client.PostAsJsonAsync($"/api/catalog/events/{Guid.NewGuid()}/review", new { approve = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReviewEndpoint_RejectRequiresReason_AndReturnsDraft()
    {
        var factory = _factory.UseInMemoryIdentity();
        await SeedPermissionAsync(factory, "catalog.events.approve.global");
        var eventId = await SeedPendingEventAsync(factory);
        var client = await CreateSessionClientAsync(factory);

        var missingReason = await client.PostAsJsonAsync($"/api/catalog/events/{eventId}/review", new { approve = false, reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);

        var rejected = await client.PostAsJsonAsync(
            $"/api/catalog/events/{eventId}/review",
            new { approve = false, reason = "Missing tax document" });

        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        using var document = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
        var data = document.RootElement.TryGetProperty("data", out var lower)
            ? lower
            : document.RootElement.GetProperty("Data");
        Assert.Equal((int)EventStatus.Draft, data.GetProperty("status").GetInt32());
    }

    private static async Task<Guid> SeedPendingEventAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var now = DateTime.UtcNow;
        var eventAggregate = Event.Create(
            "Permission smoke event", null, null, EventMode.Online, null, Guid.NewGuid(), null,
            "E-Ticket", "No-Refund", null, null, null, null, null, null, null,
            "Smoke organizer", null, null, ActorId, now.AddHours(1), now.AddDays(2), now);
        var show = eventAggregate.AddShow(now.AddHours(2), now.AddHours(3), now);
        show.AddTicketType(null, "General", 100m, 10, 1, 4, null, null, now.AddMinutes(-1), now.AddHours(1), now);
        eventAggregate.SubmitForReview(autoApprove: false, now);
        db.Events.Add(eventAggregate);
        await db.SaveChangesAsync();
        return eventAggregate.Id;
    }

    private static async Task SeedPermissionAsync(
        WebApplicationFactory<Program> factory, string permissionKey, Guid? assignedUserId = null)
    {
        var userId = assignedUserId ?? ActorId;
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        userStore.Seed(userId, "active", externalSubject: userId.ToString());
        var permission = await permissions.GetByKeyAsync(permissionKey)
            ?? await permissions.CreateAsync(new CreatePermissionRequest(permissionKey, "catalog", "global"));
        var role = await roles.CreateAsync(new CreateRoleRequest($"catalog-review-{Guid.NewGuid():N}", null, "global", IsSystem: false));
        await roles.AddPermissionAsync(role.Id, permission.Id);
        await userRoles.AssignAsync(userId, role.Id, null, null);
    }

    private static async Task SeedOrganizationPermissionAsync(
        WebApplicationFactory<Program> factory, Guid userId, Guid organizationId, string permissionKey)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        userStore.Seed(userId, "active", externalSubject: userId.ToString());
        store.AddOrgMember(organizationId, userId);
        var permission = await permissions.GetByKeyAsync(permissionKey)
            ?? await permissions.CreateAsync(new CreatePermissionRequest(permissionKey, "catalog", "organization"));
        var role = await roles.CreateAsync(new CreateRoleRequest(
            $"catalog-org-{Guid.NewGuid():N}", null, "organization", IsSystem: false));
        await roles.AddPermissionAsync(role.Id, permission.Id);
        await userRoles.AssignAsync(userId, role.Id, organizationId, null);
    }

    private static async Task<HttpClient> CreateSessionClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["admin"]);
        var csrfResponse = await client.GetAsync("/api/v1/session");
        var cookie = csrfResponse.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';')[0])
            .First(value => value.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        var csrf = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..]);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={csrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf);
        return client;
    }
}
