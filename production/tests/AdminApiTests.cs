using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.Api;
using Ticketing.Api.Tests;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class AdminApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly WebApplicationFactory<Program> _factory;

    public AdminApiTests(WebApplicationFactory<Program> factory)
    {
        System.Environment.SetEnvironmentVariable("ManualJsonFormatting", "true");
        _factory = factory;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Roles_UseCamelCaseEnvelopeAndDto(bool manualJson)
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(b => b.UseSetting("ManualJsonFormatting", manualJson.ToString()));
        await SeedAdminActorAsync(factory, "identity.roles.manage.global");
        using var client = await NewAdminClientAsync(factory);
        using var response = await client.GetAsync("/api/v1/identity/roles");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        Assert.False(json.RootElement.TryGetProperty("Data", out _));
        var role = json.RootElement.GetProperty("data")[0];
        Assert.True(role.TryGetProperty("id", out _));
        Assert.True(role.TryGetProperty("name", out _));
        Assert.False(role.TryGetProperty("Name", out _));
    }

    [Fact]
    public async Task Unauthenticated_UsersEndpoint_Returns401()
    {
        var factory = IsolatedFactory();
        var client = factory.CreateClient();

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Authenticated_WithoutPermission_Returns403()
    {
        var factory = IsolatedFactory();
        var client = await NewAdminClientAsync(factory);

        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ListUsers_WithPermission_Returns200()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.read.global");
        SeedTargetUser(factory);

        var client = await NewAdminClientAsync(factory);
        var res = await client.GetAsync("/api/v1/identity/users");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = await ReadDataAsync(res);
        Assert.Equal(JsonValueKind.Array, data.ValueKind);
        Assert.True(data.GetArrayLength() >= 1);
    }

    [Fact]
    public async Task GetUser_Missing_Returns404()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.read.global");
        var client = await NewAdminClientAsync(factory);

        var res = await client.GetAsync($"/api/v1/identity/users/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_StaleRowVersion_Returns409()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.update.global");
        var target = SeedTargetUser(factory);
        var client = await NewAdminClientAsync(factory);

        var res = await client.PatchAsJsonAsync($"/api/v1/identity/users/{target}",
            new { displayName = "New Name", expectedRowVersion = 99 });

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task LockUser_Returns200_AndStatusLocked()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.lock.global");
        var target = SeedTargetUser(factory);
        var client = await NewAdminClientAsync(factory);

        var res = await client.PostAsJsonAsync($"/api/v1/identity/users/{target}/lock",
            new { durationMinutes = 30, reason = "spam" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = await ReadDataAsync(res);
        Assert.Equal("locked", GetProperty(data, "status").GetString());
        Assert.Equal("spam", GetProperty(data, "lockReason").GetString());
        Assert.Equal(JsonValueKind.String, GetProperty(data, "lockedUntil").ValueKind);
    }

    [Fact]
    public async Task LockOwnAccount_Returns400()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.lock.global");
        var client = await NewAdminClientAsync(factory);

        var res = await client.PostAsJsonAsync($"/api/v1/identity/users/{ActorId}/lock",
            new { durationMinutes = 30 });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task BanUser_Returns200_AndRevokesSessions()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.ban.global");
        var target = SeedTargetUser(factory);
        var sessionStore = factory.Services.GetRequiredService<ISessionStore>();
        var secret = SessionTokenGenerator.NewSecret();
        await sessionStore.SaveAsync(new SessionData
        {
            SessionId = secret,
            UserId = target,
            AuthStrength = "oidc",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        var client = await NewAdminClientAsync(factory);

        var res = await client.PostAsJsonAsync($"/api/v1/identity/users/{target}/ban",
            new { reason = "abuse" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("banned", GetProperty(await ReadDataAsync(res), "status").GetString());
        Assert.Null(await sessionStore.GetAsync(secret));
    }

    [Fact]
    public async Task BanUser_WritesSynchronousAuditEntry()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.ban.global");
        var target = SeedTargetUser(factory);
        var client = await NewAdminClientAsync(factory);

        var res = await client.PostAsJsonAsync($"/api/v1/identity/users/{target}/ban",
            new { reason = "abuse" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var audit = Assert.IsType<InMemoryAuditLogService>(factory.Services.GetRequiredService<IAuditLogService>());
        var entry = Assert.Single(audit.Entries, e => e.Action == "user.ban");
        Assert.Equal(ActorId, entry.ActorUserId);
        Assert.Equal(target.ToString("N"), entry.TargetId);
        Assert.Contains("abuse", entry.MetadataJson);
    }

    [Fact]
    public async Task CreateRole_AddPermission_ListRoles_ReturnsRole()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.roles.manage.global", "identity.permissions.manage.global");
        var client = await NewAdminClientAsync(factory);

        var roleName = $"auditor-{Guid.NewGuid():N}";
        var createRole = await client.PostAsJsonAsync("/api/v1/identity/roles",
            new { name = roleName, description = "read only", scope = "global" });
        Assert.Equal(HttpStatusCode.OK, createRole.StatusCode);
        var roleId = GetProperty(await ReadDataAsync(createRole), "id").GetGuid();

        var permKey = $"identity.audit.read.{Guid.NewGuid():N}";
        var createPerm = await client.PostAsJsonAsync("/api/v1/identity/permissions",
            new { key = permKey, module = "identity", scope = "global" });
        Assert.Equal(HttpStatusCode.OK, createPerm.StatusCode);
        var permissionId = GetProperty(await ReadDataAsync(createPerm), "id").GetGuid();

        var bind = await client.PostAsJsonAsync($"/api/v1/identity/roles/{roleId}/permissions",
            new { permissionId });
        Assert.Equal(HttpStatusCode.OK, bind.StatusCode);

        var listRoles = await client.GetAsync("/api/v1/identity/roles");
        Assert.Equal(HttpStatusCode.OK, listRoles.StatusCode);
        var roles = await ReadDataAsync(listRoles);
        Assert.Contains(roles.EnumerateArray(), r => GetProperty(r, "name").GetString() == roleName);

        var listPerms = await client.GetAsync("/api/v1/identity/permissions");
        Assert.Equal(HttpStatusCode.OK, listPerms.StatusCode);
        var perms = await ReadDataAsync(listPerms);
        Assert.Contains(perms.EnumerateArray(), p => GetProperty(p, "key").GetString() == permKey);
    }

    [Fact]
    public async Task PermissionCatalog_CanUpdateAndDeleteOnlyUnusedCustomPermissions()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.roles.manage.global", "identity.permissions.manage.global");
        using var client = await NewAdminClientAsync(factory);
        var customKey = $"reports.export.{Guid.NewGuid():N}";
        using var create = await client.PostAsJsonAsync("/api/v1/identity/permissions",
            new { key = customKey, module = "reports", scope = "global", description = "Old label" });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var customId = GetProperty(await ReadDataAsync(create), "id").GetGuid();

        using var update = await client.PutAsJsonAsync($"/api/v1/identity/permissions/{customId}",
            new { key = $"{customKey}.read", module = "reports", scope = "global", description = "New label" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal($"{customKey}.read", GetProperty(await ReadDataAsync(update), "key").GetString());

        using var list = await client.GetAsync("/api/v1/identity/permissions");
        var listed = await ReadDataAsync(list);
        Assert.False(GetProperty(Assert.Single(listed.EnumerateArray(),
            item => GetProperty(item, "key").GetString() == $"{customKey}.read"), "isBuiltIn").GetBoolean());

        var roles = factory.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"role-{Guid.NewGuid():N}", null));
        using var assign = await client.PostAsJsonAsync($"/api/v1/identity/roles/{role.Id}/permissions",
            new { permissionId = customId });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        using var assignedDelete = await client.DeleteAsync($"/api/v1/identity/permissions/{customId}");
        Assert.Equal(HttpStatusCode.Conflict, assignedDelete.StatusCode);

        using var detach = await client.DeleteAsync($"/api/v1/identity/roles/{role.Id}/permissions/{customId}");
        Assert.Equal(HttpStatusCode.OK, detach.StatusCode);
        using var delete = await client.DeleteAsync($"/api/v1/identity/permissions/{customId}");
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
    }

    [Fact]
    public async Task PermissionCatalog_BuiltInPermissionsRemainReadOnly()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.permissions.manage.global");
        using var client = await NewAdminClientAsync(factory);
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var builtIn = await permissions.CreateAsync(
            new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        Assert.True(builtIn.IsBuiltIn);

        using var update = await client.PutAsJsonAsync($"/api/v1/identity/permissions/{builtIn!.Id}",
            new { key = builtIn.Key, module = builtIn.Module, scope = builtIn.Scope, description = "Edited" });
        using var delete = await client.DeleteAsync($"/api/v1/identity/permissions/{builtIn.Id}");

        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
    }

    [Fact]
    public async Task UserSearch_IsFilteredSortedAndPaginatedOnServer()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.users.read.global");
        var users = factory.Services.GetRequiredService<InMemoryUserStore>();
        users.Seed(Guid.NewGuid(), email: "zoe@example.com", displayName: "Zoe");
        users.Seed(Guid.NewGuid(), email: "alice@example.com", displayName: "Alice");
        users.Seed(Guid.NewGuid(), status: "locked", email: "ada@example.com", displayName: "Ada");
        using var client = await NewAdminClientAsync(factory);

        using var first = await client.GetAsync(
            "/api/v1/identity/users/search?query=example.com&sort=name&descending=false&page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = await ReadDataAsync(first);
        Assert.Equal("Ada", GetProperty(GetProperty(page, "items")[0], "displayName").GetString());
        Assert.Equal(3, GetProperty(page, "matched").GetInt32());
        Assert.Equal(4, GetProperty(page, "total").GetInt32());
        Assert.Equal(1, GetProperty(page, "locked").GetInt32());

        using var filtered = await client.GetAsync(
            "/api/v1/identity/users/search?query=alice&status=locked&page=1&pageSize=20");
        var noResults = await ReadDataAsync(filtered);
        Assert.Equal(0, GetProperty(noResults, "matched").GetInt32());
        Assert.Empty(GetProperty(noResults, "items").EnumerateArray());

        using var invalid = await client.GetAsync("/api/v1/identity/users/search?page=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task AssignGlobalRole_ThenRemove_Works()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.roles.manage.global");
        var target = SeedTargetUser(factory);
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"support-{Guid.NewGuid():N}", null, "global"));
        var client = await NewAdminClientAsync(factory);

        var assign = await client.PostAsJsonAsync($"/api/v1/identity/users/{target}/roles",
            new { roleId = role.Id });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();
        Assert.Contains(role.Id, await userRoles.GetRoleIdsAsync(target, null));

        var remove = await client.DeleteAsync($"/api/v1/identity/users/{target}/roles/{role.Id}");
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        Assert.DoesNotContain(role.Id, await userRoles.GetRoleIdsAsync(target, null));
    }

    [Fact]
    public async Task OrgMemberAssignment_GlobalPermission_IsDenied()
    {
        var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, "identity.roles.manage.global");
        var target = SeedTargetUser(factory);
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"org-role-{Guid.NewGuid():N}", null, "organization"));
        var client = await NewAdminClientAsync(factory);

        var res = await client.PostAsJsonAsync($"/api/v1/orgs/{Guid.NewGuid()}/members/{target}/roles",
            new { roleId = role.Id });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task OrgMemberList_GlobalOrganizationRead_ReturnsAllMembers()
    {
        var factory = IsolatedFactory();
        var orgId = Guid.NewGuid();
        var target = SeedTargetUser(factory);
        factory.Services.GetRequiredService<InMemoryRbacStore>().AddOrgMember(orgId, target);
        await SeedAdminActorAsync(factory, "identity.organizations.read.global");
        var client = await NewAdminClientAsync(factory);

        var res = await client.GetAsync($"/api/v1/orgs/{orgId}/members");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var members = await ReadDataAsync(res);
        Assert.Single(members.EnumerateArray());
        Assert.Equal(target.ToString(), GetProperty(members[0], "userId").GetString());
    }

    [Fact]
    public async Task OrgMemberRemoval_GlobalOrganizationManager_RemovesMember()
    {
        var factory = IsolatedFactory();
        var orgId = Guid.NewGuid();
        var target = SeedTargetUser(factory);
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        var member = store.AddOrgMember(orgId, target);
        await SeedAdminActorAsync(factory, "identity.organizations.manage.global");
        var client = await NewAdminClientAsync(factory);

        var res = await client.DeleteAsync($"/api/v1/orgs/{orgId}/members/{target}?rowVersion={member.RowVersion}");

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal("left", store.OrgMembers[(orgId, target)].Status);
    }

    [Fact]
    public async Task OrgMemberAssignment_WithOrgScopedPermission_Returns200()
    {
        var factory = IsolatedFactory();
        var orgId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        userStore.Seed(ActorId, "active", externalSubject: "11111111-1111-1111-1111-111111111111");
        store.AddOrgMember(orgId, ActorId, "active");
        var target = Guid.NewGuid();
        userStore.Seed(target, "active", externalSubject: target.ToString("N"));
        store.AddOrgMember(orgId, target, "active");

        var manageOrg = await permissions.GetByKeyAsync("identity.roles.manage.org")
            ?? await permissions.CreateAsync(new CreatePermissionRequest("identity.roles.manage.org", "identity", "organization"));
        var adminRole = await roles.CreateAsync(new CreateRoleRequest($"org-admin-{Guid.NewGuid():N}", null, "organization"));
        await roles.AddPermissionAsync(adminRole.Id, manageOrg.Id);
        await userRoles.AssignAsync(ActorId, adminRole.Id, orgId, null);

        var targetRole = await roles.CreateAsync(new CreateRoleRequest($"target-org-role-{Guid.NewGuid():N}", null, "organization"));
        var client = await NewAdminClientAsync(factory);

        var members = await client.GetAsync($"/api/v1/orgs/{orgId}/members");
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);

        var res = await client.PostAsJsonAsync($"/api/v1/orgs/{orgId}/members/{target}/roles",
            new { roleId = targetRole.Id });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(targetRole.Id, await userRoles.GetRoleIdsAsync(target, orgId));

        var remove = await client.DeleteAsync($"/api/v1/orgs/{orgId}/members/{target}?rowVersion=1");
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [Fact]
    public async Task OrgMemberAssignment_HeaderCannotAuthorizeDifferentRouteOrganization()
    {
        var factory = IsolatedFactory();
        var authorizedOrgId = Guid.NewGuid();
        var targetOrgId = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<InMemoryRbacStore>();
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        userStore.Seed(ActorId, "active", externalSubject: "11111111-1111-1111-1111-111111111111");
        store.AddOrgMember(authorizedOrgId, ActorId);
        store.AddOrgMember(targetOrgId, Guid.NewGuid());
        var target = Guid.NewGuid();
        userStore.Seed(target, "active", externalSubject: target.ToString("N"));
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        var manageOrg = await permissions.GetByKeyAsync("identity.roles.manage.org")
            ?? await permissions.CreateAsync(new CreatePermissionRequest("identity.roles.manage.org", "identity", "organization"));
        var adminRole = await roles.CreateAsync(new CreateRoleRequest($"org-admin-{Guid.NewGuid():N}", null, "organization"));
        await roles.AddPermissionAsync(adminRole.Id, manageOrg.Id);
        await userRoles.AssignAsync(ActorId, adminRole.Id, authorizedOrgId, null);
        var targetRole = await roles.CreateAsync(new CreateRoleRequest($"target-org-role-{Guid.NewGuid():N}", null, "organization"));
        var client = await NewAdminClientAsync(factory);
        client.DefaultRequestHeaders.Add("X-Organization-Id", authorizedOrgId.ToString());

        var res = await client.PostAsJsonAsync($"/api/v1/orgs/{targetOrgId}/members/{target}/roles",
            new { roleId = targetRole.Id });
        var memberList = await client.GetAsync($"/api/v1/orgs/{targetOrgId}/members");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        // Header lệch route: đây là 400 của EnsureRequestOrganizationMatches, không phải
        // một quyết định phân quyền (guard này chạy trước cả bước xác thực).
        Assert.Equal(HttpStatusCode.BadRequest, memberList.StatusCode);

        // Header trỏ đúng org trên route, nhưng actor không phải member của org đó:
        // bước phân quyền vẫn phải từ chối 403. Không có case này thì test trên chỉ
        // chứng minh guard header, và sẽ vẫn xanh với một client vô danh.
        var routeScopedClient = await NewAdminClientAsync(factory);
        routeScopedClient.DefaultRequestHeaders.Add("X-Organization-Id", targetOrgId.ToString());
        var routeScopedMemberList = await routeScopedClient.GetAsync($"/api/v1/orgs/{targetOrgId}/members");
        Assert.Equal(HttpStatusCode.Forbidden, routeScopedMemberList.StatusCode);

        Assert.DoesNotContain(targetRole.Id, await userRoles.GetRoleIdsAsync(target, targetOrgId));
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Forbidden)]
    public async Task TicketboxLookup_RequiresGlobalCatalogRead(bool granted, HttpStatusCode expected)
    {
        using var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory, granted ? "catalog.events.read.admin" : "identity.users.read.global");
        using var client = await NewAdminClientAsync(factory);
        using var response = await client.PostAsJsonAsync("/api/catalog/imports/sources/lookup", new[] { "123" });
        Assert.Equal(expected, response.StatusCode);
        using var audit = await client.GetAsync("/api/catalog/imports/inventory");
        Assert.Equal(granted ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Forbidden, audit.StatusCode);
        using var dashboard = await client.GetAsync("/api/catalog/imports/dashboard");
        Assert.Equal(expected, dashboard.StatusCode);
        if (granted)
        {
            using var invalid = await client.GetAsync("/api/catalog/imports/dashboard?page=0");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }

    [Fact]
    public async Task TicketboxImportContext_RequiresOrganizationAndReturnsAuthenticatedActor()
    {
        using var factory = IsolatedFactory();
        await SeedAdminActorAsync(factory);
        var orgId = await SeedImporterAsync(factory, "catalog.events.create");
        using var client = await NewAdminClientAsync(factory);
        const string path = "/api/catalog/imports/context";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Organization-Id", orgId.ToString());
        var data = (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
        Assert.Equal(ActorId, data.GetProperty("userId").GetGuid());
        Assert.Equal(orgId, data.GetProperty("organizationId").GetGuid());
    }

    private static async Task<Guid> SeedImporterAsync(WebApplicationFactory<Program> factory, params string[] keys)
    {
        var orgId = Guid.NewGuid();
        factory.Services.GetRequiredService<InMemoryRbacStore>().AddOrgMember(orgId, ActorId);
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var role = await roles.CreateAsync(new CreateRoleRequest($"import-{Guid.NewGuid():N}", null, "organization"));
        foreach (var key in keys)
        {
            var permission = await permissions.GetByKeyAsync(key)
                ?? await permissions.CreateAsync(new CreatePermissionRequest(key, key.Split('.')[0], "organization"));
            await roles.AddPermissionAsync(role.Id, permission.Id);
        }
        await factory.Services.GetRequiredService<IUserRoleService>().AssignAsync(ActorId, role.Id, orgId, null);
        return orgId;
    }

    [Fact]
    public Task TicketboxDraft_UploadConfigureCompleteAndSubmit() => RunTicketboxImportAsync(null);

    [PostgresFact]
    public async Task TicketboxPublished_WorkerCreatesPublicAvailabilityAndPassesAudit()
    {
        var connection = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve())
        {
            Database = $"ticketbox_flow_{Guid.NewGuid():N}", Pooling = false
        }.ConnectionString;
        await using var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(connection).Options);
        try
        {
            await identity.Database.MigrateAsync();
            // Prepare the shared schema before the host starts its background workers.
            await using var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
                .UseNpgsql(connection).Options);
            await using var maps = new MapDefinitionDbContext(new DbContextOptionsBuilder<MapDefinitionDbContext>()
                .UseNpgsql(connection).Options);
            await using var catalog = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
                .UseNpgsql(connection).Options);
            await inventory.Database.MigrateAsync();
            await maps.Database.MigrateAsync();
            await catalog.Database.MigrateAsync();
            await RunTicketboxImportAsync(connection);
        }
        finally
        {
            await identity.Database.EnsureDeletedAsync();
        }
    }

    private static void UsePostgres<T>(IServiceCollection services, string connection) where T : DbContext
    {
        services.RemoveAll<DbContextOptions<T>>();
        services.RemoveAll<IDbContextOptionsConfiguration<T>>();
        services.AddDbContext<T>(options => options.UseNpgsql(connection));
    }

    private async Task RunTicketboxImportAsync(string? connection)
    {
        using var factory = IsolatedFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Media:StorageProvider", "Local");
            builder.UseSetting("Media:Local:RootPath", "App_Data/test-ticketbox");
            builder.UseSetting("Catalog:AutoApproveEvents", "false");
            if (connection is null) return;
            builder.UseSetting("Outbox:Enabled", "true");
            builder.UseSetting("Outbox:PollSeconds", "1");
            builder.ConfigureServices(services =>
            {
                UsePostgres<InventoryDbContext>(services, connection);
                UsePostgres<MapDefinitionDbContext>(services, connection);
                UsePostgres<CatalogDbContext>(services, connection);
            });
        });
        await SeedAdminActorAsync(factory, "catalog.events.approve.global", "catalog.events.read.admin");
        var org = await SeedImporterAsync(factory, "catalog.events.create", "catalog.events.update",
            "catalog.events.read.own", "catalog.events.publish", "catalog.shows.manage",
            "catalog.tickettypes.manage", "media.assets.upload.org");
        if (connection is not null)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var catalog = services.GetRequiredService<CatalogDbContext>();
            await catalog.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO identity.organizations (id, legal_name, display_name, status, version, created_at, updated_at)
                VALUES ({org}, 'Import test', 'Import test', 'active', 1, now(), now())
                """);
        }
        using var client = await NewAdminClientAsync(factory);
        client.DefaultRequestHeaders.Add("X-Organization-Id", org.ToString());
        async Task<JsonElement> Post(string path, object body)
        {
            using var response = await client.PostAsJsonAsync("/api/catalog/" + path, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{path} {response.StatusCode} {text}");
            return JsonSerializer.Deserialize<JsonElement>(text).GetProperty("data");
        }
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Catalog"), "OwnerModule");
        var png = new ByteArrayContent(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        png.Headers.ContentType = new("image/png");
        form.Add(png, "File", "example.png");
        using var upload = await client.PostAsync("/api/media", form);
        var asset = (await upload.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(3, asset.GetProperty("status").GetInt32());
        var venueId = Guid.NewGuid();
        await Post("venues", new { name = "Hall", addressDetail = "HN", clientId = venueId });
        var eid = Guid.NewGuid();
        var sid = Guid.NewGuid();
        var tid = Guid.NewGuid();
        var section = Guid.NewGuid();
        // Match the crawl's precision across the event and show requests.
        var startAt = DateTime.UtcNow.Date.AddDays(5).AddHours(12);
        var endAt = startAt.AddHours(2);
        var raw = new { sourceId = 123 };
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(raw)));
        var manifest = new { eventId = eid, shows = new[] { new { id = sid, sourceKey = "123:s",
            tickets = new[] { new { id = tid, sourceKey = "123:s:t" } } } } };
        var source = new { provider = "ticketbox.vn", sourceId = "123" };
        var draft = new {
            title = "Workshop", clientId = eid, venueId, mode = 0, currency = "USD", startAt, endAt,
            bannerMediaId = asset.GetProperty("id").GetGuid(),
            externalSource = new { source.provider, source.sourceId, datasetId = "test", sourcePayload = raw,
                payloadSha256 = hash, entityManifest = manifest, resolvedPayload = new { source.sourceId, clientId = eid } }
        };
        await Post("events", draft);
        using (var admin = await NewAdminClientAsync(factory))
        {
            var partial = (await admin.GetFromJsonAsync<JsonElement>(
                "/api/catalog/imports/dashboard?status=partial")).GetProperty("data");
            Assert.Equal(1, partial.GetProperty("totals").GetProperty("partial").GetInt32());
            Assert.Equal("test", Assert.Single(partial.GetProperty("batches").EnumerateArray())
                .GetProperty("datasetId").GetString());
            Assert.Equal(0, partial.GetProperty("items")[0].GetProperty("eventStatus").GetInt32());
        }
        await Post($"events/{eid}/shows", new { clientId = sid, startAt, endAt });
        await Post($"shows/{sid}/ticket-types", new { clientId = tid, name = "GA", capacity = 30, plannedCapacity = 30,
            price = "10.00", saleStartAt = startAt.AddDays(-1), saleEndAt = startAt, salesMode = 0 });
        var replay = await Post("events", draft);
        Assert.Equal(2, replay.GetProperty("shows")[0].GetProperty("configRevision").GetInt32());
        await Post($"shows/{sid}/configuration", new {
            expectedShowRevision = 2, idempotencyKey = Guid.NewGuid(),
            mapSnapshot = new { venueId, sections = new[] { new { id = section, name = "GA", type = 0,
                gaCapacity = 30, seatCount = 0, rows = Array.Empty<object>() } } },
            ticketAssignments = new[] { new { ticketTypeId = tid, salesMode = 2, sectionId = section, overrideCapacity = 30 } }
        });
        var mine = (await client.GetFromJsonAsync<JsonElement>($"/api/catalog/events/mine/{eid}")).GetProperty("data");
        Assert.Equal(section, mine.GetProperty("shows")[0].GetProperty("ticketTypes")[0].GetProperty("seatMapSectionId").GetGuid());
        var result = await Post($"events/{eid}/source/complete", source);
        Assert.Equal("complete", result.GetProperty("status").GetString());
        Assert.False(result.GetProperty("inventoryVerified").GetBoolean());
        var submitted = await Post($"events/{eid}/submit", new { });
        Assert.Equal(1, submitted.GetProperty("status").GetInt32());
        client.DefaultRequestHeaders.Remove("X-Organization-Id");
        var published = await Post($"events/{eid}/review", new { approve = true, expectedUpdatedAt = submitted.GetProperty("updatedAt") });
        Assert.Equal(2, published.GetProperty("status").GetInt32());
        const string dashboardPath = "/api/catalog/imports/dashboard";
        async Task<JsonElement> Dashboard(string filter) =>
            (await client.GetFromJsonAsync<JsonElement>(dashboardPath + filter)).GetProperty("data");
        var dashboard = await Dashboard("?datasetId=test&search=work&status=published&page=2");
        Assert.Equal(1, dashboard.GetProperty("page").GetInt32());
        Assert.Equal(1, dashboard.GetProperty("totals").GetProperty("published").GetInt32());
        var item = Assert.Single(dashboard.GetProperty("items").EnumerateArray());
        Assert.Equal(eid, item.GetProperty("eventId").GetGuid());
        Assert.Equal("complete", item.GetProperty("sourceStatus").GetString());
        Assert.Equal(1, item.GetProperty("ticketTypes").GetInt32());
        Assert.Equal(1, item.GetProperty("shows").GetInt32());
        Assert.DoesNotContain("payload", dashboard.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty((await Dashboard("?status=partial")).GetProperty("items").EnumerateArray());
        Assert.Empty((await Dashboard("?datasetId=other")).GetProperty("items").EnumerateArray());
        if (connection is null) return;
        using var buyer = factory.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        JsonElement availability;
        do
        {
            availability = await buyer.GetFromJsonAsync<JsonElement>(
                $"/api/inventory/shows/{sid}/availability", timeout.Token);
            if (availability.GetProperty("buckets").GetArrayLength() > 0) break;
            await Task.Delay(200, timeout.Token);
        } while (true);
        Assert.Equal(sid, availability.GetProperty("showId").GetGuid());
        var bucket = Assert.Single(availability.GetProperty("buckets").EnumerateArray());
        Assert.Equal(tid, bucket.GetProperty("ticketTypeId").GetGuid());
        Assert.Equal(30, bucket.GetProperty("available").GetInt32());
        var audit = (await client.GetFromJsonAsync<JsonElement>(
            $"/api/catalog/imports/inventory?eventId={eid}")).GetProperty("data");
        Assert.Equal(0, audit.GetProperty("issueRows").GetInt32());
        var row = Assert.Single(audit.GetProperty("rows").EnumerateArray());
        Assert.Equal("123", row.GetProperty("sourceId").GetString());
        Assert.Equal(tid, row.GetProperty("ticketTypeId").GetGuid());
        Assert.Equal(30, row.GetProperty("bucketCapacity").GetInt32());
        var inventory = Assert.Single((await Dashboard("?search=123")).GetProperty("inventory").EnumerateArray());
        Assert.Equal("GA", inventory.GetProperty("ticketName").GetString());
        Assert.Equal(startAt, inventory.GetProperty("showStartAt").GetDateTime());
        Assert.Empty(inventory.GetProperty("issues").EnumerateArray());
    }

    private WebApplicationFactory<Program> IsolatedFactory() =>
        _factory.UseInMemoryIdentity();

    private static async Task SeedAdminActorAsync(WebApplicationFactory<Program> factory, params string[] permissionKeys)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var permissions = factory.Services.GetRequiredService<IPermissionService>();
        var roles = factory.Services.GetRequiredService<IRoleService>();
        var userRoles = factory.Services.GetRequiredService<IUserRoleService>();

        userStore.Seed(ActorId, "active", externalSubject: "11111111-1111-1111-1111-111111111111");
        var role = await roles.CreateAsync(new CreateRoleRequest($"global-admin-{Guid.NewGuid():N}", null, "global", IsSystem: false));
        foreach (var key in permissionKeys)
        {
            var perm = await permissions.GetByKeyAsync(key)
                ?? await permissions.CreateAsync(new CreatePermissionRequest(key, "identity", "global"));
            await roles.AddPermissionAsync(role.Id, perm.Id);
        }

        await userRoles.AssignAsync(ActorId, role.Id, null, null);
    }

    private static Guid SeedTargetUser(WebApplicationFactory<Program> factory)
    {
        var userStore = factory.Services.GetRequiredService<InMemoryUserStore>();
        var id = Guid.NewGuid();
        userStore.Seed(id, "active", externalSubject: id.ToString("N"));
        return id;
    }

    private static async Task<HttpClient> NewAdminClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        // Session phải dùng đúng ActorId mà SeedAdminActorAsync đã gán permission,
        // vì principal `sub` = session.UserId được dùng để lookup permission.
        // IDENTITY-042: endpoint admin yêu cầu MFA → session phải có bằng chứng
        // acr/amr (id_token do server lưu, ở đây giả lập claim như token Keycloak).
        var secret = await TestSessionFactory.CreateMfaOidcSessionAsync(factory, ActorId, roles: ["admin"]);
        var xsrf = await FetchXsrfTokenAsync(client);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={xsrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", xsrf);
        return client;
    }

    private static async Task<string> FetchXsrfTokenAsync(HttpClient client)
    {
        // Any safe method makes CsrfMiddleware issue the double-submit cookie.
        var res = await client.GetAsync("/api/v1/session");
        var setCookies = res.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(c => c.Split(';')[0].Trim()).ToList()
            : new List<string>();
        var pair = setCookies.FirstOrDefault(c => c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        if (pair is null)
        {
            throw new InvalidOperationException("XSRF-TOKEN cookie was not issued.");
        }

        // The Set-Cookie value is percent-encoded (e.g. '=' -> %3D). Send the
        // decoded value in both the cookie and the header so the double-submit
        // comparison in CsrfMiddleware sees identical strings.
        return Uri.UnescapeDataString(pair["XSRF-TOKEN=".Length..]);
    }

    private static async Task<JsonElement> ReadDataAsync(HttpResponseMessage res)
    {
        var json = await res.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.False(root.TryGetProperty("Data", out _));
        return root.GetProperty("data").Clone();
    }

    private static JsonElement GetProperty(JsonElement element, string name)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value.Clone();
            }
        }

        throw new KeyNotFoundException($"Property '{name}' was not found in the response.");
    }
}
