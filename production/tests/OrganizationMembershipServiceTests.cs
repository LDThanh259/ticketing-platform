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
        var orgId = Guid.NewGuid();
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var service = new InMemoryOrganizationMembershipService(store, users, new AllowAllOrgDecisionService());

        var member = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId));
        Assert.Equal("active", member.Status);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId)));
        var updated = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("suspended", member.RowVersion));
        Assert.Equal("suspended", updated.Status);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", member.RowVersion)));

        var left = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", updated.RowVersion));
        Assert.Contains(await service.ListUserCandidatesAsync(orgId), candidate => candidate.Id == userId);
        var rejoined = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId));
        Assert.Equal("active", rejoined.Status);
        Assert.Equal(left.Id, rejoined.Id);
        Assert.Equal(left.RowVersion + 1, rejoined.RowVersion);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId)));
    }

    private sealed class AllowAllOrgDecisionService : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(orgId is not null);
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
