using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using IAuthorizationDecisionService = Ticketing.Core.Contracts.IAuthorizationDecisionService;
using Xunit;

public class AuthorizationDecisionServiceTests
{
    private readonly InMemoryRbacStore _store = new();
    private readonly InMemoryRoleService _roles;
    private readonly InMemoryPermissionService _permissions;
    private readonly InMemoryUserRoleService _userRoles;
    private readonly InMemoryUserPermissionService _userPermissions;
    private readonly FakeOrgAuth _orgAuth = new();
    private readonly AuthorizationDecisionService _decisions;

    public AuthorizationDecisionServiceTests()
    {
        _roles = new InMemoryRoleService(_store);
        _permissions = new InMemoryPermissionService(_store);
        _userRoles = new InMemoryUserRoleService(_store);
        _userPermissions = new InMemoryUserPermissionService(_store);
        _decisions = NewDecisions();
    }

    [Fact]
    public async Task RoleGrantedPermission_IsAllowed_AndUnknownKeyIsDenied()
    {
        var user = NewUser();
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        Assert.True(await _decisions.HasPermissionAsync(user, "identity.users.read.global", null));
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.global", null)); // default-deny
    }

    [Fact]
    public async Task UserWithNoRoles_IsDeniedByDefault()
    {
        var user = NewUser();

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.read.global", null));
    }

    [Fact]
    public async Task UserPermissionAllow_WithoutRole_IsAllowed()
    {
        var user = NewUser();
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.read.global", "identity", "global"));
        await _userPermissions.AssignAsync(user, perm.Id, null, "allow", null);

        Assert.True(await _decisions.HasPermissionAsync(user, "identity.users.read.global", null));
    }

    [Fact]
    public async Task UserPermissionDeny_OverridesRoleAllow_AtSameScope()
    {
        var user = NewUser();
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);
        await _userPermissions.AssignAsync(user, perm.Id, null, "deny", null);

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.global", null));
    }

    [Fact]
    public async Task CollectEffects_ShowsBothSources_BeforeDecision()
    {
        var user = NewUser();
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);
        await _userPermissions.AssignAsync(user, perm.Id, null, "deny", null);

        var effects = await _decisions.CollectPermissionEffectsAsync(user, null);

        Assert.True(effects.TryGetValue("identity.users.lock.global", out var list));
        Assert.Contains("allow", list);
        Assert.Contains("deny", list);
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.global", null));
    }

    [Fact]
    public async Task OrgRole_AppliesOnlyInAssignedOrg_AndNotForGlobalRequest()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        var orgB = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.Organizations[orgB] = ("Org B", "org-b", "active");
        _store.AddOrgMember(orgA, user, "active");
        _orgAuth.ActiveOrgs.Add(orgA);
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, orgA, null);

        Assert.True(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", orgA));
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", orgB));
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", null));
    }

    [Fact]
    public async Task LegacyGlobalRoleAssignmentAtOrganizationScopeDoesNotGrantOrganizationPermission()
    {
        var user = NewUser();
        var orgId = Guid.NewGuid();
        _store.Organizations[orgId] = ("Org", "org", "active");
        _store.AddOrgMember(orgId, user, "active");
        _orgAuth.ActiveOrgs.Add(orgId);
        var globalRole = await _roles.CreateAsync(new CreateRoleRequest("legacy_global_role", null, "global"));
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("identity.roles.manage.org", "identity", "organization"));
        await _roles.AddPermissionAsync(globalRole.Id, permission.Id);
        _store.UserRolesByUser.GetOrAdd(user, _ => new())[(globalRole.Id, orgId)] =
            new InMemoryRbacStore.UserRoleRow(Guid.NewGuid(), user, globalRole.Id, orgId, null, DateTime.UtcNow);

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.roles.manage.org", orgId));
    }

    [Fact]
    public async Task ScopeBoth_GlobalAssignment_DoesNotApply_WhenOrgIdPresent()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.AddOrgMember(orgA, user, "active");
        _orgAuth.ActiveOrgs.Add(orgA);
        var role = await _roles.CreateAsync(new CreateRoleRequest("support", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("events.manage", "events", "both"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        Assert.True(await _decisions.HasPermissionAsync(user, "events.manage", null));
        Assert.False(await _decisions.HasPermissionAsync(user, "events.manage", orgA));

        // Org-scoped role riêng mới có hiệu lực trong org đó.
        var orgRole = await _roles.CreateAsync(new CreateRoleRequest("support_org", null, "organization"));
        await _roles.AddPermissionAsync(orgRole.Id, perm.Id);
        await _userRoles.AssignAsync(user, orgRole.Id, orgA, null);
        Assert.True(await _decisions.HasPermissionAsync(user, "events.manage", orgA));
    }

    [Fact]
    public async Task GlobalPermission_DoesNotBypassOrg_WithoutConfiguredOverride()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.AddOrgMember(orgA, user, "active");
        _orgAuth.ActiveOrgs.Add(orgA);
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        Assert.True(await _decisions.HasPermissionAsync(user, "identity.users.lock.global", null));
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.global", orgA));
    }

    [Fact]
    public async Task GlobalPermission_WithConfiguredOverride_AppliesInOrgContext()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        _orgAuth.ActiveOrgs.Add(orgA);
        var decisions = NewDecisions("identity.users.lock.global");
        var role = await _roles.CreateAsync(new CreateRoleRequest("admin", null, "global"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);

        Assert.True(await decisions.HasPermissionAsync(user, "identity.users.lock.global", orgA));
    }

    [Fact]
    public async Task SuspendedOrgMember_OrgPermissionsDenied_EvenWithRoleAssigned()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.AddOrgMember(orgA, user, "suspended");
        // orgA không nằm trong ActiveOrgs → coi như suspended/left.
        var role = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var perm = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(role.Id, perm.Id);
        await _userRoles.AssignAsync(user, role.Id, orgA, null);

        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", orgA));
    }

    [Fact]
    public async Task SuspendedOrgMember_RetainsGlobalPermissionAtGlobalScope()
    {
        var user = NewUser();
        var orgA = Guid.NewGuid();
        _store.Organizations[orgA] = ("Org A", "org-a", "active");
        _store.AddOrgMember(orgA, user, "suspended");
        var role = await _roles.CreateAsync(new CreateRoleRequest("global_admin", null, "global"));
        var permission = await _permissions.CreateAsync(new CreatePermissionRequest("identity.organizations.manage.global", "identity", "global"));
        await _roles.AddPermissionAsync(role.Id, permission.Id);
        await _userRoles.AssignAsync(user, role.Id, null, null);
        var orgRole = await _roles.CreateAsync(new CreateRoleRequest("org_admin", null, "organization"));
        var orgPermission = await _permissions.CreateAsync(new CreatePermissionRequest("identity.users.lock.org", "identity", "organization"));
        await _roles.AddPermissionAsync(orgRole.Id, orgPermission.Id);
        await _userRoles.AssignAsync(user, orgRole.Id, orgA, null);

        // Not present in ActiveOrgs means membership is suspended or left.
        Assert.False(await _decisions.HasPermissionAsync(user, "identity.users.lock.org", orgA));
        Assert.True(await _decisions.HasPermissionAsync(user, "identity.organizations.manage.global", null));
    }

    private Guid NewUser()
    {
        var userId = Guid.NewGuid();
        _store.KnownUsers[userId] = 1;
        return userId;
    }

    private AuthorizationDecisionService NewDecisions(params string[] overrides) => new(
        new TwoLayerPermissionCache(_roles, _userRoles, _userPermissions, new TicketingIdentityOptions()),
        _orgAuth,
        _permissions,
        new TicketingIdentityOptions { GlobalPermissionOverrides = overrides });

    private sealed class FakeOrgAuth : IOrgAuthorizationService
    {
        public HashSet<Guid> ActiveOrgs { get; } = new();

        public Task<bool> IsMemberAsync(string userId, string organizationId) => Task.FromResult(false);

        public Task<bool> IsActiveMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ActiveOrgs.Contains(orgId));
    }
}

public class PermissionAuthorizationHandlerTests
{
    [Fact]
    public async Task AuthenticatedUser_WithPermission_Succeeds()
    {
        var decisions = new StubDecisionService { Result = true };
        var handler = new PermissionAuthorizationHandler(decisions);
        var userId = Guid.NewGuid();
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", userId.ToString("n")) }, "Test"));
        var httpContext = NewHttpContext(new RequirePermissionAttribute("identity.users.lock.global"));
        httpContext.Request.RouteValues["orgId"] = Guid.NewGuid().ToString();
        var context = new AuthorizationHandlerContext(new[] { new PermissionRequirement() }, user, httpContext);

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
        Assert.Equal(userId, decisions.LastUserId);
        Assert.Equal("identity.users.lock.global", decisions.LastPermission);
        Assert.NotNull(decisions.LastOrgId);
    }

    [Fact]
    public async Task AuthenticatedUser_WithoutPermission_Fails()
    {
        var decisions = new StubDecisionService { Result = false };
        var handler = new PermissionAuthorizationHandler(decisions);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", Guid.NewGuid().ToString("n")) }, "Test"));
        var context = new AuthorizationHandlerContext(
            new[] { new PermissionRequirement() },
            user,
            NewHttpContext(new RequirePermissionAttribute("identity.users.lock.global")));

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task AnonymousUser_Fails()
    {
        var decisions = new StubDecisionService { Result = true };
        var handler = new PermissionAuthorizationHandler(decisions);
        var user = new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "Test"));
        var context = new AuthorizationHandlerContext(
            new[] { new PermissionRequirement() },
            user,
            NewHttpContext(new RequirePermissionAttribute("identity.users.lock.global")));

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
        Assert.Null(decisions.LastUserId);
    }

    [Fact]
    public async Task Endpoint_WithoutPermissionAttribute_Succeeds()
    {
        var decisions = new StubDecisionService { Result = false };
        var handler = new PermissionAuthorizationHandler(decisions);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", Guid.NewGuid().ToString("n")) }, "Test"));
        var context = new AuthorizationHandlerContext(
            new[] { new PermissionRequirement() },
            user,
            NewHttpContext(null));

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
        Assert.Null(decisions.LastPermission);
    }

    private static DefaultHttpContext NewHttpContext(RequirePermissionAttribute? attribute)
    {
        var httpContext = new DefaultHttpContext();
        var metadata = attribute is null
            ? new EndpointMetadataCollection()
            : new EndpointMetadataCollection(attribute);
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadata, "test"));
        return httpContext;
    }

    private sealed class StubDecisionService : IAuthorizationDecisionService
    {
        public bool Result { get; set; }
        public Guid? LastUserId { get; private set; }
        public string? LastPermission { get; private set; }
        public Guid? LastOrgId { get; private set; }

        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)
        {
            LastUserId = userId;
            LastPermission = permissionKey;
            LastOrgId = orgId;
            return Task.FromResult(Result);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
