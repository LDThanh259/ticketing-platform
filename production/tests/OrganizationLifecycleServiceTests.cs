using Ticketing.Identity.Infrastructure;
using IAuthorizationDecisionService = Ticketing.Core.Contracts.IAuthorizationDecisionService;
using Xunit;

public sealed class OrganizationLifecycleServiceTests
{
    [Fact]
    public async Task CreateWithOwnerIsAtomicAndUpdateUsesVersion()
    {
        var store = new InMemoryRbacStore(); var users = new InMemoryUserStore(store); var userId = Guid.NewGuid(); users.Seed(userId, email: "owner@example.test");
        var roleId = SeedOwnerRole(store);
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
    public async Task OwnerRoleWithoutManagementPermissionCannotCreateOrganization()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        users.Seed(owner);
        var roleId = Guid.NewGuid();
        store.Roles[roleId] = new InMemoryRbacStore.RoleRow(roleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var service = new InMemoryOrganizationLifecycleService(store, users);

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "invalid-owner", owner), Guid.NewGuid()));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, error.ErrorCode);
        Assert.Empty(store.OrganizationDetails);
        Assert.Empty(store.OrgMembers);
        Assert.Empty(store.UserRolesByUser);
    }

    [Fact]
    public async Task WrongScopeOwnerPermissionCannotCreateOrganization()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        users.Seed(owner);
        SeedOwnerRole(store);
        var permission = store.Permissions.Values.Single(item => item.Key == "identity.roles.manage.org");
        store.Permissions[permission.Id] = permission with { Scope = "global" };
        var service = new InMemoryOrganizationLifecycleService(store, users);

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "wrong-owner-scope", owner), Guid.NewGuid()));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, error.ErrorCode);
        Assert.Empty(store.OrganizationDetails);
        Assert.Empty(store.OrgMembers);
        Assert.Empty(store.UserRolesByUser);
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

        var leftError = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            membership.UpdateMemberAsync(org.Id, owner, new UpdateOrganizationMemberRequest("left", member.RowVersion), Guid.NewGuid()));
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, leftError.ErrorCode);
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
    public async Task OwnerRecoveryCannotReplaceAnExistingValidOwner()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        users.Seed(owner);
        users.Seed(replacement);
        SeedOwnerRole(store);
        var service = new InMemoryOrganizationLifecycleService(store, users);
        var org = await service.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "valid-owner", owner), Guid.NewGuid());

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => service.RestoreOwnerAsync(org.Id, replacement, Guid.NewGuid()));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationAlreadyHasValidOwner, error.ErrorCode);
        Assert.False(store.OrgMembers.ContainsKey((org.Id, replacement)));
        Assert.False(store.UserRolesByUser.TryGetValue(replacement, out var replacementRoles)
            && replacementRoles.Keys.Any(assignment => assignment.OrgId == org.Id));
    }

    [Fact]
    public async Task OwnerRecoveryWithDirectDenyLeavesSuspendedMemberUnchanged()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var formerOwner = Guid.NewGuid();
        var target = Guid.NewGuid();
        users.Seed(formerOwner);
        users.Seed(target);
        SeedOwnerRole(store);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "owner-restore-deny", formerOwner), Guid.NewGuid());
        store.OrgMembers[(org.Id, formerOwner)] = store.OrgMembers[(org.Id, formerOwner)] with { Status = "left" };
        store.AddOrgMember(org.Id, target, "suspended");
        var permission = store.Permissions.Values.Single(item => item.Key == "identity.roles.manage.org");
        await new InMemoryUserPermissionService(store).AssignAsync(target, permission.Id, org.Id, "deny", Guid.NewGuid());

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            lifecycle.RestoreOwnerAsync(org.Id, target, Guid.NewGuid()));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, error.ErrorCode);
        Assert.Equal("suspended", store.OrgMembers[(org.Id, target)].Status);
        Assert.False(store.UserRolesByUser.TryGetValue(target, out var targetRoles)
            && targetRoles.Keys.Any(assignment => assignment.OrgId == org.Id));
        Assert.Equal("deny", Assert.Single(await new InMemoryUserPermissionService(store).ListAtScopeAsync(target, org.Id)).Effect);
    }

    [Fact]
    public async Task DenyingOwnerManagementPermissionCannotRemoveTheLastValidOwner()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        users.Seed(owner);
        SeedOwnerRole(store);
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users);
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "owner-deny", owner), Guid.NewGuid());
        var ownerPermission = store.Permissions.Values.Single(permission => permission.Key == "identity.roles.manage.org");
        var overrides = new InMemoryUserPermissionService(store);

        var error = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() =>
            overrides.AssignAsync(owner, ownerPermission.Id, org.Id, "deny", Guid.NewGuid()));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, error.ErrorCode);
        Assert.Empty(await overrides.ListAtScopeAsync(owner, org.Id));
        Assert.Equal("active", store.OrgMembers[(org.Id, owner)].Status);
    }

    [Fact]
    public async Task RemovingCustomRoleCapabilityCannotBreakLastOwnerInvariant()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var owner = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(owner);
        store.Organizations[orgId] = ("Org", "org", "active");
        store.AddOrgMember(orgId, owner, "active");
        var permission = Guid.NewGuid();
        store.Permissions[permission] = new InMemoryRbacStore.PermissionRow(permission, "identity.roles.manage.org", "identity", "organization", null, DateTime.UtcNow, DateTime.UtcNow);
        var ownerRoleId = Guid.NewGuid();
        store.Roles[ownerRoleId] = new InMemoryRbacStore.RoleRow(ownerRoleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var customRole = await new InMemoryRoleService(store, users).CreateAsync(new CreateRoleRequest("custom_owner_management", null, "organization"));
        await new InMemoryRoleService(store, users).AddPermissionAsync(customRole.Id, permission);
        var assignments = new InMemoryUserRoleService(store, users: users);
        await assignments.AssignAsync(owner, ownerRoleId, orgId, null);
        await assignments.AssignAsync(owner, customRole.Id, orgId, null);
        var roles = new InMemoryRoleService(store, users);

        var roleError = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => roles.RemovePermissionAsync(customRole.Id, permission));
        var assignmentError = await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ConflictException>(() => assignments.RemoveAsync(owner, customRole.Id, orgId));

        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, roleError.ErrorCode);
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.OrganizationOwnerInvariantViolation, assignmentError.ErrorCode);
        Assert.Contains(permission, store.RolePermissions[customRole.Id]);
        Assert.Contains((customRole.Id, (Guid?)orgId), store.UserRolesByUser[owner].Keys);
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
        var permissionId = Guid.NewGuid();
        store.Permissions[permissionId] = new InMemoryRbacStore.PermissionRow(permissionId, "identity.roles.manage.org", "identity", "organization", null, DateTime.UtcNow, DateTime.UtcNow);
        store.RolePermissions[roleId] = new SortedSet<Guid> { permissionId };
        return roleId;
    }

    private sealed class AllowAllDecisionService : IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
