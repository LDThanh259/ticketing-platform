using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class PermissionCacheTests
{
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryRoleService _roles;
    private readonly InMemoryPermissionService _permissions;
    private readonly InMemoryUserRoleService _userRoles;
    private readonly InMemoryUserPermissionService _userPermissions;
    private readonly TwoLayerPermissionCache _cache;

    public PermissionCacheTests()
    {
        _roles = new InMemoryRoleService(_store);
        _permissions = new InMemoryPermissionService(_store);
        _userRoles = new InMemoryUserRoleService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _userPermissions = new InMemoryUserPermissionService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _cache = new TwoLayerPermissionCache(_roles, _userRoles, _userPermissions, new IdentityOptions());
    }

    [Fact]
    public async Task RolePermissionChange_IsVisibleToAllHolders_WithoutWaitingTtl()
    {
        var read = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        var lockPerm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"));
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        await _roles.AddPermissionAsync(role.Id, read.Id);

        var users = new[] { NewUser(), NewUser(), NewUser() };
        foreach (var user in users)
        {
            await _userRoles.AssignAsync(user, role.Id, null, null);
        }

        // Prime cache lớp 2 cho cả 3 user (set chưa có lock).
        foreach (var user in users)
        {
            var primed = await _cache.GetUserPermissionSetAsync(user, null);
            Assert.Contains("identity.users.read.global", primed.Effects.Keys);
            Assert.DoesNotContain("identity.users.lock.global", primed.Effects.Keys);
        }

        // Đổi role_permissions → permission_version tăng.
        await _roles.AddPermissionAsync(role.Id, lockPerm.Id);

        // Request kế tiếp của cả 3 user thấy quyền mới — không cần đợi TTL.
        foreach (var user in users)
        {
            var fresh = await _cache.GetUserPermissionSetAsync(user, null);
            Assert.Contains("allow", fresh.Effects["identity.users.lock.global"]);
        }
    }

    [Fact]
    public async Task AssignUserPermission_InvalidatesLayer2_Immediately()
    {
        var user = NewUser();
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.publish", "events", "both"));

        var before = await _cache.GetUserPermissionSetAsync(user, null);
        Assert.Empty(before.Effects);

        await _userPermissions.AssignAsync(user, perm.Id, null, "allow", null);

        var after = await _cache.GetUserPermissionSetAsync(user, null);
        Assert.Contains("allow", after.Effects["events.publish"]);
    }

    [Fact]
    public async Task RemoveUserPermission_InvalidatesLayer2_Immediately()
    {
        var user = NewUser();
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.publish", "events", "both"));
        await _userPermissions.AssignAsync(user, perm.Id, null, "allow", null);

        Assert.Contains("allow", (await _cache.GetUserPermissionSetAsync(user, null)).Effects["events.publish"]);

        await _userPermissions.RemoveAsync(user, perm.Id, null);

        Assert.False((await _cache.GetUserPermissionSetAsync(user, null)).Effects.ContainsKey("events.publish"));
    }

    [Fact]
    public async Task RemoveUserRole_IsPickedUpOnNextRead()
    {
        var user = NewUser();
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.create", "events", "both"));
        var role = await _roles.CreateAsync(new CreateRoleRequest("organizer", null, "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        Assert.Contains("allow", (await _cache.GetUserPermissionSetAsync(user, null)).Effects["events.create"]);

        await _userRoles.RemoveAsync(user, role.Id, null);

        Assert.False((await _cache.GetUserPermissionSetAsync(user, null)).Effects.ContainsKey("events.create"));
    }

    [Fact]
    public async Task GlobalAndOrgScopes_AreCachedAsSeparateSets()
    {
        var user = NewUser();
        var org = Guid.NewGuid();
        var globalPerm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        var orgPerm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        var globalRole = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var orgRole = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        await _roles.AddPermissionAsync(globalRole.Id, globalPerm.Id);
        await _roles.AddPermissionAsync(orgRole.Id, orgPerm.Id);
        await _userRoles.AssignAsync(user, globalRole.Id, null, null);
        await _userRoles.AssignAsync(user, orgRole.Id, org, null);

        var globalSet = await _cache.GetUserPermissionSetAsync(user, null);
        var orgSet = await _cache.GetUserPermissionSetAsync(user, org);

        Assert.Contains("identity.users.read.global", globalSet.Effects.Keys);
        Assert.DoesNotContain("identity.users.lock.org", globalSet.Effects.Keys);
        Assert.Contains("identity.users.lock.org", orgSet.Effects.Keys);
        Assert.DoesNotContain("identity.users.read.global", orgSet.Effects.Keys);
    }

    private Guid NewUser()
    {
        var userId = Guid.NewGuid();
        _store.KnownUsers[userId] = 1;
        return userId;
    }
}