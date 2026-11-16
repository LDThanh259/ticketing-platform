using Ticketing.Identity.Infrastructure;
using IAuthorizationDecisionService = Ticketing.Core.Contracts.IAuthorizationDecisionService;
using Xunit;

public sealed class OrganizationMembershipServiceTests
{
    [Fact]
    public async Task AddUpdateDuplicateAndConcurrencyAreValidated()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        users.Seed(userId, email: "member@example.test", displayName: "Member");
        var actorId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var service = new InMemoryOrganizationMembershipService(store, users, new AllowAllOrgDecisionService());

        var member = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actorId);
        Assert.Equal("active", member.Status);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actorId));
        var updated = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("suspended", member.RowVersion), actorId);
        Assert.Equal("suspended", updated.Status);
        var stale = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", member.RowVersion), actorId));
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.MembershipVersionConflict, stale.ErrorCode);

        var left = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", updated.RowVersion), actorId);
        Assert.Contains(await service.ListUserCandidatesAsync(orgId), candidate => candidate.Id == userId);
        var rejoined = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actorId);
        Assert.Equal("active", rejoined.Status);
        Assert.Equal(left.Id, rejoined.Id);
        Assert.Equal(left.RowVersion + 1, rejoined.RowVersion);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actorId));
    }

    [Theory]
    [InlineData("active", "suspended", "identity.roles.manage.org", true)]
    [InlineData("suspended", "active", "identity.roles.manage.org", true)]
    [InlineData("active", "left", "identity.organizations.manage.global", false)]
    [InlineData("suspended", "left", "identity.organizations.manage.global", false)]
    [InlineData("left", "active", "identity.organizations.manage.global", false)]
    [InlineData("left", "suspended", "identity.organizations.manage.global", false)]
    public async Task StatusTransitionsUseTheirRequiredPermissionScope(string from, string to, string permission, bool orgScoped)
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(userId);
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var member = store.AddOrgMember(orgId, userId, from);
        var decisions = new RecordingDecisionService((key, scope) =>
            key == permission && (orgScoped ? scope == orgId : scope is null));
        var service = new InMemoryOrganizationMembershipService(store, users, decisions);

        var updated = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest(to, member.RowVersion), actorId);

        Assert.Equal(to, updated.Status);
        var check = Assert.Single(decisions.Checks);
        Assert.Equal(permission, check.PermissionKey);
        Assert.Equal(orgScoped ? orgId : null, check.OrgId);
    }

    [Fact]
    public async Task OrganizationScopedPermissionCannotAuthorizeTransitionToLeft()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(userId);
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var member = store.AddOrgMember(orgId, userId);
        var decisions = new RecordingDecisionService((_, scope) => scope is not null);
        var service = new InMemoryOrganizationMembershipService(store, users, decisions);

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ForbiddenException>(() =>
            service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", member.RowVersion), actorId));

        var check = Assert.Single(decisions.Checks);
        Assert.Equal("identity.organizations.manage.global", check.PermissionKey);
        Assert.Null(check.OrgId);
    }

    [Theory]
    [InlineData("active", "suspended")]
    [InlineData("suspended", "active")]
    public async Task GlobalManagerCannotChangeActiveAndSuspendedMembersWithoutOrgRole(string from, string to)
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(userId);
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var member = store.AddOrgMember(orgId, userId, from);
        var decisions = new RecordingDecisionService((key, scope) =>
            key == "identity.organizations.manage.global" && scope is null);
        var service = new InMemoryOrganizationMembershipService(store, users, decisions);

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ForbiddenException>(() =>
            service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest(to, member.RowVersion), actorId));

        Assert.Equal(from, store.OrgMembers[(orgId, userId)].Status);
        Assert.Equal(("identity.roles.manage.org", (Guid?)orgId), Assert.Single(decisions.Checks));
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("left")]
    public async Task UserCannotSuspendOrLeaveTheirOwnMembershipEvenWithGlobalPermission(string status)
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(userId);
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var member = store.AddOrgMember(orgId, userId);
        var decisions = new RecordingDecisionService((_, _) => true);
        var service = new InMemoryOrganizationMembershipService(store, users, decisions);

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest(status, member.RowVersion), userId));
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.MembershipSelfChangeForbidden, error.ErrorCode);

        Assert.Empty(decisions.Checks);
    }

    [Fact]
    public async Task LeftMembershipClearsOnlyItsOrganizationAssignmentsAndReAddStartsClean()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var orgA = Guid.NewGuid();
        var orgB = Guid.NewGuid();
        users.Seed(userId);
        store.Organizations[orgA] = ("Org A", "org-a", "active");
        store.Organizations[orgB] = ("Org B", "org-b", "active");
        var audit = new InMemoryAuditLogService();
        var decisions = new AllowAllOrgDecisionService();
        var memberships = new InMemoryOrganizationMembershipService(store, users, decisions, audit);
        var member = await memberships.AddMemberAsync(orgA, new AddOrganizationMemberRequest(userId), actorId);
        await memberships.AddMemberAsync(orgB, new AddOrganizationMemberRequest(userId), actorId);

        var roles = new InMemoryRoleService(store);
        var userRoles = new InMemoryUserRoleService(store, users: users, audit: audit);
        var globalRole = await roles.CreateAsync(new CreateRoleRequest("global_test", null, "global"));
        var orgRole = await roles.CreateAsync(new CreateRoleRequest("org_test", null, "organization"));
        await userRoles.AssignAsync(userId, globalRole.Id, null, actorId);
        await userRoles.AssignAsync(userId, orgRole.Id, orgA, actorId);
        await userRoles.AssignAsync(userId, orgRole.Id, orgB, actorId);

        var permissions = new InMemoryPermissionService(store);
        var userPermissions = new InMemoryUserPermissionService(store, audit: audit);
        var globalPermission = await permissions.CreateAsync(new CreatePermissionRequest("global.test", "test", "global"));
        var orgPermission = await permissions.CreateAsync(new CreatePermissionRequest("org.test", "test", "organization"));
        await userPermissions.AssignAsync(userId, globalPermission.Id, null, "allow", actorId);
        await userPermissions.AssignAsync(userId, orgPermission.Id, orgA, "allow", actorId);
        await userPermissions.AssignAsync(userId, orgPermission.Id, orgB, "deny", actorId);

        var left = await memberships.UpdateMemberAsync(orgA, userId,
            new UpdateOrganizationMemberRequest("left", member.RowVersion), actorId);
        Assert.Equal("left", left.Status);
        Assert.Contains((await userRoles.ListForUserAsync(userId)), row => row.RoleId == globalRole.Id && row.OrgId is null);
        Assert.Contains((await userRoles.ListForUserAsync(userId)), row => row.RoleId == orgRole.Id && row.OrgId == orgB);
        Assert.DoesNotContain((await userRoles.ListForUserAsync(userId)), row => row.OrgId == orgA);
        Assert.Contains((await userPermissions.ListForUserAsync(userId)), row => row.PermissionId == globalPermission.Id && row.OrgId is null);
        Assert.Contains((await userPermissions.ListForUserAsync(userId)), row => row.PermissionId == orgPermission.Id && row.OrgId == orgB);
        Assert.DoesNotContain((await userPermissions.ListForUserAsync(userId)), row => row.OrgId == orgA);

        var rejoined = await memberships.AddMemberAsync(orgA, new AddOrganizationMemberRequest(userId), actorId);
        Assert.Equal("active", rejoined.Status);
        Assert.DoesNotContain((await userRoles.ListForUserAsync(userId)), row => row.OrgId == orgA);
        Assert.DoesNotContain((await userPermissions.ListForUserAsync(userId)), row => row.OrgId == orgA);
        Assert.Contains((await audit.QueryAsync(action: "organization.member.status")).Items,
            entry => entry.MetadataJson?.Contains("\"toStatus\":\"left\"", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task AssignmentServicesRejectRoleAndPermissionScopeMismatchWithoutWriting()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(userId);
        store.AddOrgMember(orgId, userId, "active");
        var roles = new InMemoryRoleService(store);
        var globalRole = await roles.CreateAsync(new CreateRoleRequest("global_test", null, "global"));
        var orgRole = await roles.CreateAsync(new CreateRoleRequest("org_test", null, "organization"));
        var userRoles = new InMemoryUserRoleService(store, users: users);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() => userRoles.AssignAsync(userId, globalRole.Id, orgId, null));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() => userRoles.AssignAsync(userId, orgRole.Id, null, null));
        Assert.Empty(await userRoles.ListForUserAsync(userId));

        var permissions = new InMemoryPermissionService(store);
        var globalPermission = await permissions.CreateAsync(new CreatePermissionRequest("global.test", "test", "global"));
        var orgPermission = await permissions.CreateAsync(new CreatePermissionRequest("org.test", "test", "organization"));
        var overrides = new InMemoryUserPermissionService(store);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() => overrides.AssignAsync(userId, globalPermission.Id, orgId, "allow", null));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() => overrides.AssignAsync(userId, orgPermission.Id, null, "allow", null));
        Assert.Empty(await overrides.ListForUserAsync(userId));
    }

    private sealed class AllowAllOrgDecisionService : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }

    private sealed class RecordingDecisionService(Func<string, Guid?, bool> allow) : IAuthorizationDecisionService
    {
        public List<(string PermissionKey, Guid? OrgId)> Checks { get; } = [];
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)
        {
            Checks.Add((permissionKey, orgId));
            return Task.FromResult(allow(permissionKey, orgId));
        }
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
