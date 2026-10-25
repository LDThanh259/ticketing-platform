using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Xunit;

public class OrgAuthorizationServiceTests
{
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryOrgAuthorizationService _orgAuth;
    private readonly InMemoryRoleService _roles;
    private readonly InMemoryPermissionService _permissions;
    private readonly InMemoryUserRoleService _userRoles;
    private readonly InMemoryUserPermissionService _userPermissions;
    private readonly TwoLayerPermissionCache _cache;
    private readonly AuthorizationDecisionService _decisions;

    public OrgAuthorizationServiceTests()
    {
        _orgAuth = new InMemoryOrgAuthorizationService(_store);
        _roles = new InMemoryRoleService(_store);
        _permissions = new InMemoryPermissionService(_store);
        _userRoles = new InMemoryUserRoleService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _userPermissions = new InMemoryUserPermissionService(_store, new Lazy<IPermissionCache>(() => _cache!));
        _cache = new TwoLayerPermissionCache(_roles, _userRoles, _userPermissions, new TicketingIdentityOptions());
        _decisions = new AuthorizationDecisionService(_cache, _orgAuth, new TicketingIdentityOptions());
    }

    [Fact]
    public async Task ActiveMember_IsMember_And_IsActive()
    {
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        _store.AddOrgMember(orgId, userId, "active");

        Assert.True(await _orgAuth.IsMemberAsync(userId.ToString("n"), orgId.ToString("n")));
        Assert.True(await _orgAuth.IsActiveMemberAsync(userId, orgId));
    }

    [Fact]
    public async Task SuspendedMember_IsMember_ButNotActive()
    {
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        _store.AddOrgMember(orgId, userId, "suspended");

        Assert.True(await _orgAuth.IsMemberAsync(userId.ToString("n"), orgId.ToString("n")));
        Assert.False(await _orgAuth.IsActiveMemberAsync(userId, orgId));
    }

    [Fact]
    public async Task LeftMember_IsNeitherMemberNorActive()
    {
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        _store.AddOrgMember(orgId, userId, "left");

        Assert.False(await _orgAuth.IsMemberAsync(userId.ToString("n"), orgId.ToString("n")));
        Assert.False(await _orgAuth.IsActiveMemberAsync(userId, orgId));
    }

    [Fact]
    public async Task NonMember_IsDenied()
    {
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();

        Assert.False(await _orgAuth.IsMemberAsync(userId.ToString("n"), orgId.ToString("n")));
        Assert.False(await _orgAuth.IsActiveMemberAsync(userId, orgId));
    }

    [Fact]
    public async Task InvalidGuidStrings_AreDenied()
    {
        Assert.False(await _orgAuth.IsMemberAsync("not-a-guid", "testorg"));
        Assert.False(await _orgAuth.IsMemberAsync("11111111-1111-1111-1111-111111111111", "testorg"));
    }

    [Fact]
    public async Task ActiveMember_OrgScopedPermission_IsAllowed()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var org = Guid.NewGuid();
        _store.Organizations[org] = ("Org", "org", "active");
        _store.AddOrgMember(org, user, "active");
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, org, null);

        Assert.True(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", org));
    }

    [Fact]
    public async Task SuspendedMember_OrgScopedPermission_IsDenied()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var org = Guid.NewGuid();
        _store.AddOrgMember(org, user, "suspended");
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.NotFoundException>(() => _userRoles.AssignAsync(user, role.Id, org, null));

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", org));
    }

    [Fact]
    public async Task NonMember_OrgScopedPermission_IsDenied_EvenWithRoleAssignment()
    {
        var user = Guid.NewGuid();
        _store.KnownUsers[user] = 1;
        var org = Guid.NewGuid();
        _store.Organizations[org] = ("Org", "org", "active");
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, org, null);

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", org));
    }
}
