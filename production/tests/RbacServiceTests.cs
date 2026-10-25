using Ticketing.Core.Exceptions;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class RbacServiceTests
{
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryRoleService _roles;
    private readonly InMemoryPermissionService _permissions;
    private readonly InMemoryUserRoleService _userRoles;
    private readonly InMemoryUserPermissionService _userPermissions;

    public RbacServiceTests()
    {
        _roles = new InMemoryRoleService(_store);
        _permissions = new InMemoryPermissionService(_store);
        _userRoles = new InMemoryUserRoleService(_store);
        _userPermissions = new InMemoryUserPermissionService(_store);
    }

    [Fact]
    public async Task CreateRole_ThenGet_ReturnsMatchingRole()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", "Admin test role", "global"));

        var loaded = await _roles.GetAsync(role.Id);

        Assert.NotNull(loaded);
        Assert.Equal("admin", loaded.Name);
        Assert.Equal("global", loaded.Scope);
        Assert.False(loaded.IsSystem);
        Assert.Equal(1, loaded.PermissionVersion);
    }

    [Fact]
    public async Task CreateRole_ClientCannotMarkRoleAsSystem()
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            _roles.CreateAsync(new CreateRoleRequest("admin", null, "global", IsSystem: true)));
        Assert.Empty(_store.Roles);
    }

    [Fact]
    public async Task CreateRole_DuplicateName_ThrowsConflict()
    {
        await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));

        await Assert.ThrowsAsync<ConflictException>(
            () => _roles.CreateAsync(new CreateRoleRequest("admin", null, "global")));
    }

    [Fact]
    public async Task CreateRole_WithInvalidScope_ThrowsValidation()
    {
        await Assert.ThrowsAsync<ValidationException>(
            () => _roles.CreateAsync(new CreateRoleRequest("bad", null, "tenant")));
    }

    [Fact]
    public async Task UpdateRole_WithStaleRowVersion_ThrowsConflict()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));

        var updated = await _roles.UpdateAsync(role.Id, new UpdateRoleRequest("admin", "new desc", role.RowVersion));
        Assert.Equal(2, updated.RowVersion);

        await Assert.ThrowsAsync<ConflictException>(
            () => _roles.UpdateAsync(role.Id, new UpdateRoleRequest("admin", "stale", role.RowVersion)));
    }

    [Fact]
    public async Task DeleteRole_SystemRole_Throws()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        _store.Roles[role.Id] = _store.Roles[role.Id] with { IsSystem = true };

        await Assert.ThrowsAsync<ConflictException>(() => _roles.DeleteAsync(role.Id));
    }

    [Fact]
    public async Task SystemRoleIsReadOnlyForUserMetadataAndPermissionChanges()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("seeded", null, "global"));
        _store.Roles[role.Id] = _store.Roles[role.Id] with { IsSystem = true };
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("events.read", "events", "both"));

        var update = await Assert.ThrowsAsync<ConflictException>(() =>
            _roles.UpdateAsync(role.Id, new UpdateRoleRequest("seeded", "changed", role.RowVersion)));
        var add = await Assert.ThrowsAsync<ConflictException>(() => _roles.AddPermissionAsync(role.Id, permission.Id));
        var remove = await Assert.ThrowsAsync<ConflictException>(() => _roles.RemovePermissionAsync(role.Id, permission.Id));
        var delete = await Assert.ThrowsAsync<ConflictException>(() => _roles.DeleteAsync(role.Id));

        Assert.All(new[] { update, add, remove, delete }, error => Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.SystemRoleReadOnly, error.ErrorCode));
        Assert.False(_store.RolePermissions.ContainsKey(role.Id));
        Assert.Equal("seeded", _store.Roles[role.Id].Name);
    }

    [Fact]
    public async Task DeleteRole_AssignedRole_ThrowsConflict()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var role = await _roles.CreateAsync(new CreateRoleRequest("organizer", null, "global"));
        await _userRoles.AssignAsync(user, role.Id, null, null);

        await Assert.ThrowsAsync<ConflictException>(() => _roles.DeleteAsync(role.Id));
    }

    [Fact]
    public async Task AddPermission_ToRole_BumpsPermissionVersion()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("organizer", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.create", "events", "both"));
        var before = await _roles.GetPermissionSnapshotAsync(role.Id);

        await _roles.AddPermissionAsync(role.Id, perm.Id);

        var after = await _roles.GetPermissionSnapshotAsync(role.Id);
        Assert.Equal(before.PermissionVersion + 1, after.PermissionVersion);
        Assert.Equal(new[] { "events.create" }, after.PermissionKeys);
    }

    [Fact]
    public async Task RemovePermission_FromRole_BumpsPermissionVersion()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("organizer", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.create", "events", "both"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        var before = await _roles.GetPermissionSnapshotAsync(role.Id);

        await _roles.RemovePermissionAsync(role.Id, perm.Id);

        var after = await _roles.GetPermissionSnapshotAsync(role.Id);
        Assert.Equal(before.PermissionVersion + 1, after.PermissionVersion);
        Assert.Empty(after.PermissionKeys);
    }

    [Fact]
    public async Task Permission_GetByKey_ReturnsMatch()
    {
        await _permissions.CreateAsync(new CreatePermissionRequest("events.create", "events", "both"));

        var loaded = await _permissions.GetByKeyAsync("events.create");

        Assert.NotNull(loaded);
        Assert.Equal("events", loaded.Module);
        Assert.Equal("both", loaded.Scope);
    }

    [Fact]
    public async Task AssignUserRole_Twice_DoesNotDuplicate()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var role = await _roles.CreateAsync(new CreateRoleRequest("customer", null, "global"));

        await _userRoles.AssignAsync(user, role.Id, null, null);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        var assignments = await _userRoles.ListForUserAsync(user);
        Assert.Single(assignments);
        Assert.Equal(role.Id, assignments[0].RoleId);
    }

    [Fact]
    public async Task AssignUserRole_ToMissingUser_ThrowsNotFound()
    {
        var role = await _roles.CreateAsync(new CreateRoleRequest("customer", null, "global"));

        await Assert.ThrowsAsync<NotFoundException>(
            () => _userRoles.AssignAsync(Guid.NewGuid(), role.Id, null, null));
    }

    [Fact]
    public async Task AssignUserPermission_DenyOverridesAllow_AtSameScope()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.publish", "events", "both"));

        await _userPermissions.AssignAsync(user, perm.Id, null, "allow", null);
        await _userPermissions.AssignAsync(user, perm.Id, null, "deny", null);

        var overrides = await _userPermissions.ListAtScopeAsync(user, null);
        Assert.Single(overrides);
        Assert.Equal("deny", overrides[0].Effect);
    }

    [Fact]
    public async Task AssignUserPermission_WithInvalidEffect_ThrowsValidation()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.publish", "events", "both"));

        await Assert.ThrowsAsync<ValidationException>(
            () => _userPermissions.AssignAsync(user, perm.Id, null, "grant", null));
    }

    [Fact]
    public async Task OrgAndGlobalRoleAssignments_AreScopedSeparately()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var orgA = Guid.NewGuid();
        var orgB = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.Organizations[orgB] = ("Org B", "org-b", "active");
        _store.AddOrgMember(orgA, user, "active");
        _store.AddOrgMember(orgB, user, "active");
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));

        await _userRoles.AssignAsync(user, role.Id, orgA, null);
        await _userRoles.AssignAsync(user, role.Id, orgB, null);

        Assert.Single(await _userRoles.GetRoleIdsAsync(user, orgA));
        Assert.Single(await _userRoles.GetRoleIdsAsync(user, orgB));
        Assert.Empty(await _userRoles.GetRoleIdsAsync(user, null));
        Assert.Equal(2, (await _userRoles.ListForUserAsync(user)).Count);
    }
}
