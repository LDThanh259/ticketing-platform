using Ticketing.Identity.Infrastructure;
using IAuthorizationDecisionService = Ticketing.Core.Contracts.IAuthorizationDecisionService;
using Xunit;

public sealed class OrganizationLifecycleServiceTests
{
    [Fact]
    public async Task CreateWithOwnerIsAtomicAndUpdateUsesVersion()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var userId = Guid.NewGuid(); users.Seed(userId, email: "owner@example.test");
        var roleId = Guid.NewGuid(); store.Roles[roleId] = new InMemoryRbacStore.RoleRow(roleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var service = new InMemoryOrganizationLifecycleService(store, users);
        var created = await service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "My-Org", userId), Guid.NewGuid());
        Assert.Equal("my-org", created.Slug); Assert.Contains((created.Id, userId), store.OrgMembers.Keys); Assert.Contains(store.UserRolesByUser[userId].Keys, x => x == (roleId, created.Id));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.UpdateAsync(created.Id, new UpdateOrganizationRequest("Legal 2", "Display 2", "my-org", 0), Guid.NewGuid()));
    }

    [Fact]
    public async Task InvalidOwnerAndDuplicateSlugDoNotCreateOrganization()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var service = new InMemoryOrganizationLifecycleService(store, users);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "org"), Guid.NewGuid()));
        Assert.Empty(store.OrganizationDetails);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.NotFoundException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "org", Guid.NewGuid()), Guid.NewGuid()));
        Assert.Empty(store.OrganizationDetails);

        var owner = Guid.NewGuid();
        users.Seed(owner);
        SeedOwnerRole(store);
        await service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "org", owner), Guid.NewGuid());
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal 2", "Display 2", "ORG", owner), Guid.NewGuid()));
        Assert.Single(store.OrganizationDetails);
    }

    [Fact]
    public async Task DisableRequiresVersionAndBlocksInMemoryMembershipOperations()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var userId = Guid.NewGuid(); users.Seed(userId); SeedOwnerRole(store);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        var membership = new InMemoryOrganizationMembershipService(store, users, new AllowAllDecisionService());
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "disabled-test", userId), Guid.NewGuid());
        await lifecycle.DisableAsync(org.Id, org.Version, Guid.NewGuid());
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => membership.AddMemberAsync(org.Id, new AddOrganizationMemberRequest(userId), Guid.NewGuid()));
        Assert.DoesNotContain((await membership.ListManageableOrganizationsAsync(Guid.NewGuid())), x => x.Id == org.Id);
    }

    [Fact]
    public async Task MissingOwnerRoleDoesNotLeaveInMemoryOrganization()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var owner = Guid.NewGuid(); users.Seed(owner);
        var service = new InMemoryOrganizationLifecycleService(store, users);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.NotFoundException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "no-role", owner), Guid.NewGuid()));
        Assert.Empty(store.OrganizationDetails); Assert.Empty(store.Organizations); Assert.Empty(store.OrgMembers);
    }

    [Fact]
    public async Task LastOwnerCannotLeaveOrBeRemovedOrHaveOwnerRoleRemoved()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        users.Seed(owner);
        var roleId = SeedOwnerRole(store);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "last-owner", owner), Guid.NewGuid());
        var member = store.OrgMembers[(org.Id, owner)];
        var membership = new InMemoryOrganizationMembershipService(store, users, new AllowAllDecisionService());

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            membership.UpdateMemberAsync(org.Id, owner, new UpdateOrganizationMemberRequest("left", member.RowVersion), Guid.NewGuid()));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            membership.RemoveMemberAsync(org.Id, owner, member.RowVersion, Guid.NewGuid()));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            new InMemoryUserRoleService(store, users: users).RemoveAsync(owner, roleId, org.Id));

        Assert.Equal("active", store.OrgMembers[(org.Id, owner)].Status);
    }

    [Fact]
    public async Task OwnerRecoveryRestoresMembershipRoleAndWritesAudit()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var formerOwner = Guid.NewGuid();
        var restoredOwner = Guid.NewGuid();
        var actor = Guid.NewGuid();
        users.Seed(formerOwner);
        users.Seed(restoredOwner);
        var roleId = SeedOwnerRole(store);
        var audit = new InMemoryAuditLogService();
        var service = new InMemoryOrganizationLifecycleService(store, users, audit);
        var org = await service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "restore-owner", formerOwner), actor);
        store.OrgMembers[(org.Id, formerOwner)] = store.OrgMembers[(org.Id, formerOwner)] with { Status = "left" };

        await service.RestoreOwnerAsync(org.Id, restoredOwner, actor);

        Assert.Equal("active", store.OrgMembers[(org.Id, restoredOwner)].Status);
        Assert.Contains(store.UserRolesByUser[restoredOwner].Keys, assignment => assignment == (roleId, org.Id));
        var entry = Assert.Single((await audit.QueryAsync(action: "organization.owner.restore")).Items);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal("organization", entry.TargetType);
        Assert.Equal(org.Id.ToString("N"), entry.TargetId);
    }

    [Fact]
    public async Task LastActiveOwnerCannotBeDisabled()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        var actor = Guid.NewGuid();
        users.Seed(owner);
        SeedOwnerRole(store);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "protected-owner", owner), actor);
        var admin = new InMemoryUserAdminService(users, new InMemorySessionStore());

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => admin.DisableAsync(owner, "test", actor));
        Assert.Equal("active", users.Get(owner)!.Status);
    }

    private static Guid SeedOwnerRole(InMemoryRbacStore store)
    {
        var roleId = Guid.NewGuid();
        store.Roles[roleId] = new InMemoryRbacStore.RoleRow(roleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        return roleId;
    }

    private sealed class AllowAllDecisionService : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
