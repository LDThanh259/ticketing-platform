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
        _permissions = new InMemoryPermissionService(
            _store,
            new Lazy<IPermissionCache>(() => _cache!));
        _userRoles = new InMemoryUserRoleService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _userPermissions = new InMemoryUserPermissionService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _cache = new TwoLayerPermissionCache(_roles, _userRoles, _userPermissions, new TicketingIdentityOptions());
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
    public async Task UpdatingPermissionKey_InvalidatesDirectAndRoleAssignments()
    {
        var directUser = NewUser();
        var roleUser = NewUser();
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("demo.reports.read", "demo", "global"));
        var role = await _roles.CreateAsync(new CreateRoleRequest("reports-reader", null, "global"));
        await _roles.AddPermissionAsync(role.Id, permission.Id);
        await _userRoles.AssignAsync(roleUser, role.Id, null, null);
        await _userPermissions.AssignAsync(directUser, permission.Id, null, "allow", null);

        Assert.Contains("demo.reports.read", (await _cache.GetUserPermissionSetAsync(directUser, null)).Effects.Keys);
        Assert.Contains("demo.reports.read", (await _cache.GetUserPermissionSetAsync(roleUser, null)).Effects.Keys);

        await _permissions.UpdateAsync(permission.Id,
            new UpdatePermissionRequest("demo.reports.view", "reports", "global"));

        var directAfter = await _cache.GetUserPermissionSetAsync(directUser, null);
        var roleAfter = await _cache.GetUserPermissionSetAsync(roleUser, null);
        Assert.DoesNotContain("demo.reports.read", directAfter.Effects.Keys);
        Assert.Contains("allow", directAfter.Effects["demo.reports.view"]);
        Assert.DoesNotContain("demo.reports.read", roleAfter.Effects.Keys);
        Assert.Contains("allow", roleAfter.Effects["demo.reports.view"]);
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
        _store.Organizations[org] = ("Org", "org", "active");
        _store.AddOrgMember(org, user, "active");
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

    [Fact]
    public async Task MismatchedRoleAndAssignmentScopes_DoNotGrantPermissionsFromCache()
    {
        var user = NewUser();
        var org = Guid.NewGuid();
        _store.Organizations[org] = ("Org", "org", "active");
        _store.AddOrgMember(org, user, "active");

        var globalPermission = await _permissions.CreateAsync(
            new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        var orgPermission = await _permissions.CreateAsync(
            new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        var globalRole = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var orgRole = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        await _roles.AddPermissionAsync(globalRole.Id, globalPermission.Id);
        await _roles.AddPermissionAsync(orgRole.Id, orgPermission.Id);

        // Bypass assignment validation to model stale/corrupt persisted rows. A global
        // role assigned to an organization and an organization role assigned globally
        // must remain inert even if the cache is asked for those matching row scopes.
        var assignments = _store.UserRolesByUser.GetOrAdd(user, _ => new());
        assignments[(globalRole.Id, org)] = new InMemoryRbacStore.UserRoleRow(
            Guid.NewGuid(), user, globalRole.Id, org, null, DateTime.UtcNow);
        assignments[(orgRole.Id, null)] = new InMemoryRbacStore.UserRoleRow(
            Guid.NewGuid(), user, orgRole.Id, null, null, DateTime.UtcNow);

        var orgSet = await _cache.GetUserPermissionSetAsync(user, org);
        var globalSet = await _cache.GetUserPermissionSetAsync(user, null);

        Assert.DoesNotContain("identity.users.read.global", orgSet.Effects.Keys);
        Assert.DoesNotContain("identity.users.lock.org", globalSet.Effects.Keys);
    }

    [Fact]
    public async Task CacheHit_RevalidatesUserOverridesAgainstSource()
    {
        var countingPermissions = new CountingUserPermissionService(_userPermissions);
        var cache = new TwoLayerPermissionCache(_roles, _userRoles, countingPermissions, new TicketingIdentityOptions());
        var user = NewUser();

        _ = await cache.GetUserPermissionSetAsync(user, null);
        _ = await cache.GetUserPermissionSetAsync(user, null);

        Assert.Equal(2, countingPermissions.ListAtScopeCalls);
    }

    [Fact]
    public async Task InvalidateUser_ForcesRebuildOnNextRead()
    {
        var countingPermissions = new CountingUserPermissionService(_userPermissions);
        var cache = new TwoLayerPermissionCache(_roles, _userRoles, countingPermissions, new TicketingIdentityOptions());
        var user = NewUser();

        _ = await cache.GetUserPermissionSetAsync(user, null);
        cache.InvalidateUserAsync(user);
        _ = await cache.GetUserPermissionSetAsync(user, null);

        Assert.Equal(2, countingPermissions.ListAtScopeCalls);
    }

    [Fact]
    public async Task TtlExpiry_TriggersReload()
    {
        var countingPermissions = new CountingUserPermissionService(_userPermissions);
        var cache = new TwoLayerPermissionCache(
            _roles,
            _userRoles,
            countingPermissions,
            new TicketingIdentityOptions { CacheTtlSeconds = 1 });
        var user = NewUser();

        _ = await cache.GetUserPermissionSetAsync(user, null);
        await Task.Delay(TimeSpan.FromSeconds(16));
        _ = await cache.GetUserPermissionSetAsync(user, null);

        Assert.Equal(2, countingPermissions.ListAtScopeCalls);
    }

    [Fact]
    public async Task ConcurrentReads_SameKey_DoNotDuplicateRoleSnapshotLoad()
    {
        var user = NewUser();
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.view", "events", "both"));
        var role = await _roles.CreateAsync(new CreateRoleRequest("viewer", null, "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        var delayedRoles = new DelayedRoleService(_roles, TimeSpan.FromMilliseconds(50));
        var cache = new TwoLayerPermissionCache(delayedRoles, _userRoles, _userPermissions, new TicketingIdentityOptions());
        var tasks = Enumerable.Range(0, 20)
            .Select(_ => cache.GetUserPermissionSetAsync(user, null))
            .ToArray();

        var sets = await Task.WhenAll(tasks);

        Assert.All(sets, set => Assert.Contains("events.view", set.Effects.Keys));
        Assert.Equal(1, delayedRoles.SnapshotCallCount);
    }

    private Guid NewUser()
    {
        var userId = Guid.NewGuid();
        _store.KnownUsers[userId] = 1;
        return userId;
    }

    private sealed class CountingUserPermissionService : IUserPermissionService
    {
        private readonly IUserPermissionService _inner;
        private int _listAtScopeCalls;

        public CountingUserPermissionService(IUserPermissionService inner) => _inner = inner;

        public int ListAtScopeCalls => Volatile.Read(ref _listAtScopeCalls);

        public Task AssignAsync(Guid userId, Guid permissionId, Guid? orgId, string effect, Guid? assignedBy, CancellationToken cancellationToken = default) =>
            _inner.AssignAsync(userId, permissionId, orgId, effect, assignedBy, cancellationToken);

        public Task RemoveAsync(Guid userId, Guid permissionId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null) =>
            _inner.RemoveAsync(userId, permissionId, orgId, cancellationToken, removedBy);

        public Task<IReadOnlyList<UserPermissionAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            _inner.ListForUserAsync(userId, cancellationToken);

        public Task<IReadOnlyList<UserPermissionAssignment>> ListAtScopeAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _listAtScopeCalls);
            return _inner.ListAtScopeAsync(userId, orgId, cancellationToken);
        }
    }

    private sealed class DelayedRoleService : IRoleService
    {
        private readonly IRoleService _inner;
        private readonly TimeSpan _delay;
        private int _snapshotCallCount;

        public DelayedRoleService(IRoleService inner, TimeSpan delay)
        {
            _inner = inner;
            _delay = delay;
        }

        public int SnapshotCallCount => Volatile.Read(ref _snapshotCallCount);

        public Task<RoleDto?> GetAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            _inner.GetAsync(roleId, cancellationToken);

        public Task<IReadOnlyList<RoleDto>> ListAsync(string? scope = null, CancellationToken cancellationToken = default) =>
            _inner.ListAsync(scope, cancellationToken);

        public Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateAsync(request, cancellationToken);

        public Task<RoleDto> UpdateAsync(Guid roleId, UpdateRoleRequest request, CancellationToken cancellationToken = default) =>
            _inner.UpdateAsync(roleId, request, cancellationToken);

        public Task DeleteAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            _inner.DeleteAsync(roleId, cancellationToken);

        public Task AddPermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default) =>
            _inner.AddPermissionAsync(roleId, permissionId, cancellationToken);

        public Task RemovePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default) =>
            _inner.RemovePermissionAsync(roleId, permissionId, cancellationToken);

        public async Task<RolePermissionSnapshot> GetPermissionSnapshotAsync(Guid roleId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _snapshotCallCount);
            await Task.Delay(_delay, cancellationToken);
            return await _inner.GetPermissionSnapshotAsync(roleId, cancellationToken);
        }
    }
}
