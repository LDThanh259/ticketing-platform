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
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", member.RowVersion), actorId));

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
    public async Task GlobalAdminCanChangeActiveAndSuspendedMembersWithoutOrgRole(string from, string to)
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

        var updated = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest(to, member.RowVersion), actorId);

        Assert.Equal(to, updated.Status);
        Assert.Collection(decisions.Checks,
            check => Assert.Equal(("identity.roles.manage.org", (Guid?)orgId), check),
            check => Assert.Equal(("identity.organizations.manage.global", (Guid?)null), check));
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

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest(status, member.RowVersion), userId));

        Assert.Empty(decisions.Checks);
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
