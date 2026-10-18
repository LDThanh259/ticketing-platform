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
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.NotFoundException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "org", Guid.NewGuid()), Guid.NewGuid()));
        Assert.Empty(store.OrganizationDetails);
        await service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "org"), Guid.NewGuid());
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.CreateAsync(new CreateOrganizationRequest("Legal 2", "Display 2", "ORG"), Guid.NewGuid()));
    }

    [Fact]
    public async Task DisableRequiresVersionAndBlocksInMemoryMembershipOperations()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var userId = Guid.NewGuid(); users.Seed(userId);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        var membership = new InMemoryOrganizationMembershipService(store, users, new AllowAllDecisionService());
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "disabled-test"), Guid.NewGuid());
        await lifecycle.DisableAsync(org.Id, org.Version, Guid.NewGuid());
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => membership.AddMemberAsync(org.Id, new AddOrganizationMemberRequest(userId)));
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

    private sealed class AllowAllDecisionService : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
