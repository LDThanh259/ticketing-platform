using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Api;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Resources;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>Phase 1.3: API nhân sự sự kiện qua pipeline thật (session, CSRF, bộ lọc lỗi).</summary>
public sealed class EventStaffApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task OrganizationOwner_AssignsUpdatesAndRevokesInternalStaff()
    {
        var app = Enabled();
        var organizationId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId,
            EventPermissionMatrix.OrganizationEventsManagePermission, EventPermissionMatrix.OrganizationEventStaffManagePermission);
        AddMember(app, organizationId, staffId);
        var eventId = await SeedEventAsync(app, organizationId);
        var client = await SessionAsync(app, OwnerId);
        var members = $"/api/catalog/events/{eventId}/members";

        var candidates = await Data(await client.GetAsync($"{members}/candidates"));
        Assert.Contains(candidates.EnumerateArray(), c => c.GetProperty("userId").GetGuid() == staffId);

        var created = await client.PostAsJsonAsync(members, new { userId = staffId, roles = new[] { EventRoleCodes.Manager, EventRoleCodes.Scanner } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var member = await Data(created);
        var memberId = member.GetProperty("id").GetGuid();
        var rowVersion = member.GetProperty("rowVersion").GetInt32();
        Assert.Equal("active", member.GetProperty("status").GetString());

        var duplicate = await client.PostAsJsonAsync(members, new { userId = staffId, roles = new[] { EventRoleCodes.Scanner } });
        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, BusinessErrorCodes.EventMemberAlreadyAssigned);

        var releaseTwo = await client.PostAsJsonAsync(members, new { userId = Guid.NewGuid(), roles = new[] { EventRoleCodes.Accountant } });
        await AssertProblemAsync(releaseTwo, HttpStatusCode.BadRequest, BusinessErrorCodes.EventRoleNotAvailable);

        var stale = await client.PatchAsJsonAsync($"{members}/{memberId}", new { roles = new[] { EventRoleCodes.Manager }, rowVersion = rowVersion + 5 });
        await AssertProblemAsync(stale, HttpStatusCode.Conflict, BusinessErrorCodes.EventMemberVersionConflict);

        var updated = await Data(await client.PatchAsJsonAsync($"{members}/{memberId}", new { roles = new[] { EventRoleCodes.Manager }, rowVersion }));
        Assert.Equal([EventRoleCodes.Manager], updated.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        // Gỡ soát vé kết thúc bản ghi cũ và trả bản ghi mới; các thao tác sau dùng id mới.
        Assert.NotEqual(memberId, updated.GetProperty("id").GetGuid());
        memberId = updated.GetProperty("id").GetGuid();
        rowVersion = updated.GetProperty("rowVersion").GetInt32();

        var list = await Data(await client.GetAsync(members));
        Assert.Single(list.GetProperty("members").EnumerateArray());
        Assert.Contains(list.GetProperty("inheritedManagers").EnumerateArray(), m => m.GetProperty("userId").GetGuid() == OwnerId);

        var preview = await Data(await client.DeleteAsync($"{members}/{memberId}?rowVersion={rowVersion}&dryRun=true"));
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("revokedAt").ValueKind);

        var revoked = await Data(await client.DeleteAsync($"{members}/{memberId}?rowVersion={rowVersion}"));
        Assert.NotEqual(JsonValueKind.Null, revoked.GetProperty("revokedAt").ValueKind);
        Assert.Empty((await Data(await client.GetAsync(members))).GetProperty("members").EnumerateArray());
    }

    [Fact]
    public async Task AssignedManager_SeesOwnAccess_ButCannotManageStaff()
    {
        var app = Enabled();
        var organizationId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId, EventPermissionMatrix.OrganizationEventStaffManagePermission);
        AddMember(app, organizationId, staffId);
        var eventId = await SeedEventAsync(app, organizationId);
        var other = await SeedEventAsync(app, organizationId);
        var owner = await SessionAsync(app, OwnerId);
        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync(
            $"/api/catalog/events/{eventId}/members", new { userId = staffId, roles = new[] { EventRoleCodes.Manager } })).StatusCode);

        var staff = await SessionAsync(app, staffId);
        var access = await Data(await staff.GetAsync($"/api/catalog/events/{eventId}/access"));
        Assert.Contains(EventPermissions.Update, access.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/api/catalog/events/{eventId}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/catalog/events/{other}/access")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/catalog/events/{other}/members")).StatusCode);

        var assigned = await Data(await staff.GetAsync("/api/catalog/events/assigned"));
        Assert.Equal([eventId], assigned.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("eventId").GetGuid()));
    }

    [Fact]
    public async Task StaffEndpoints_Return404_WhenFlagIsOff()
    {
        var app = factory.UseInMemoryIdentity();
        var organizationId = Guid.NewGuid();
        await GrantOrganizationAsync(app, OwnerId, organizationId, EventPermissionMatrix.OrganizationEventStaffManagePermission);
        var eventId = await SeedEventAsync(app, organizationId);
        var client = await SessionAsync(app, OwnerId);

        await AssertProblemAsync(await client.GetAsync($"/api/catalog/events/{eventId}/members"),
            HttpStatusCode.NotFound, BusinessErrorCodes.EventMembershipDisabled);
    }

    private WebApplicationFactory<Program> Enabled() =>
        factory.UseInMemoryIdentity().WithWebHostBuilder(b => b.UseSetting("Features:EventMembershipV1", "true"));

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("data").Clone();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, int code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {body}");
        using var document = JsonDocument.Parse(body);
        Assert.Equal(code, document.RootElement.GetProperty("code").GetInt32());
    }

    private static async Task<Guid> SeedEventAsync(WebApplicationFactory<Program> app, Guid organizationId)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var start = DateTime.UtcNow.AddDays(5);
        var ev = Event.Create("Sự kiện nhân sự", null, null, EventMode.Online, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null, null, Guid.NewGuid(), start, start.AddDays(1), organizationId: organizationId);
        ev.AddShow(start.AddHours(1), start.AddHours(4));
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        return ev.Id;
    }

    private static void AddMember(WebApplicationFactory<Program> app, Guid organizationId, Guid userId)
    {
        app.Services.GetRequiredService<InMemoryUserStore>().Seed(userId, "active", externalSubject: userId.ToString());
        app.Services.GetRequiredService<InMemoryRbacStore>().AddOrgMember(organizationId, userId);
    }

    private static async Task GrantOrganizationAsync(
        WebApplicationFactory<Program> app, Guid userId, Guid organizationId, params string[] permissionKeys)
    {
        AddMember(app, organizationId, userId);
        var permissions = app.Services.GetRequiredService<IPermissionService>();
        var roles = app.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"event-staff-{Guid.NewGuid():N}", null, "organization", IsSystem: false));
        foreach (var key in permissionKeys)
        {
            var permission = await permissions.GetByKeyAsync(key)
                ?? await permissions.CreateAsync(new CreatePermissionRequest(key, "catalog", "organization"));
            await roles.AddPermissionAsync(role.Id, permission.Id);
        }
        await app.Services.GetRequiredService<IUserRoleService>().AssignAsync(userId, role.Id, organizationId, null);
    }

    private static async Task<HttpClient> SessionAsync(WebApplicationFactory<Program> app, Guid userId)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(app, userId, roles: ["customer"]);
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
