using Microsoft.Extensions.Configuration;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Services;
using Xunit;

public sealed class EventMembershipFoundationTests
{
    [Fact]
    public void ScannerEligibilityComesOnlyFromTheScannerRole()
    {
        Assert.DoesNotContain(EventPermissions.ScannerEligible, EventPermissionMatrix.OrganizationManagerPermissions);
        Assert.DoesNotContain(EventPermissions.ScannerEligible, EventPermissionMatrix.CreatorLegacyPermission.Keys);
        foreach (var (role, permissions) in EventPermissionMatrix.RolePermissions)
            Assert.Equal(role == EventRoleCodes.Scanner, permissions.Contains(EventPermissions.ScannerEligible));
    }

    [Fact]
    public void StaffManagementNeverComesFromOrganizationManagerCreatorOrRoles()
    {
        Assert.DoesNotContain(EventPermissions.StaffManage, EventPermissionMatrix.OrganizationManagerPermissions);
        Assert.DoesNotContain(EventPermissions.StaffManage, EventPermissionMatrix.CreatorLegacyPermission.Keys);
        Assert.DoesNotContain(EventPermissionMatrix.RolePermissions.Values, permissions => permissions.Contains(EventPermissions.StaffManage));
    }

    [Fact]
    public void ReleaseOneEventManagerCanEditButNotSeeMoneyOrSubmit()
    {
        var manager = EventPermissionMatrix.PermissionsForRoles([EventRoleCodes.Manager]);
        Assert.Contains(EventPermissions.Update, manager);
        Assert.Contains(EventPermissions.ShowsManage, manager);
        Assert.Contains(EventPermissions.TicketTypesManage, manager);
        Assert.Contains(EventPermissions.MapsEdit, manager);
        foreach (var denied in new[]
                 {
                     EventPermissions.PayoutUpdate, EventPermissions.Submit, EventPermissions.Cancel,
                     EventPermissions.OrdersRead, EventPermissions.FinanceRead, EventPermissions.PaymentsConfirm,
                     EventPermissions.AttendeesEmailRead, EventPermissions.ReportsOperationsRead
                 })
            Assert.DoesNotContain(denied, manager);
    }

    [Fact]
    public void OnlyOrganizationManagersSeeFullCustomerEmail()
    {
        Assert.Contains(EventPermissions.AttendeesEmailRead, EventPermissionMatrix.OrganizationManagerPermissions);
        Assert.DoesNotContain(EventPermissionMatrix.RolePermissions.Values, permissions => permissions.Contains(EventPermissions.AttendeesEmailRead));
    }

    [Fact]
    public void EveryPermissionCodeInTheMatrixIsKnownAndEveryCreatorMappingPointsToASeededPermission()
    {
        foreach (var permission in EventPermissionMatrix.RolePermissions.Values.SelectMany(x => x).Concat(EventPermissionMatrix.OrganizationManagerPermissions))
            Assert.True(EventPermissions.IsKnown(permission), permission);
        var seeded = SeedCatalog.Permissions.Select(permission => permission.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (eventPermission, legacy) in EventPermissionMatrix.CreatorLegacyPermission)
        {
            Assert.True(EventPermissions.IsKnown(eventPermission), eventPermission);
            Assert.Contains(legacy, seeded);
        }
        Assert.Equal(EventRoleCodes.All.Order(), EventPermissionMatrix.RolePermissions.Keys.Order());
    }

    [Fact]
    public void OwnerAndAdminRolesReceiveTheNewOrganizationPermissions()
    {
        foreach (var role in new[] { "org_owner", "org_admin" })
        {
            var keys = SeedCatalog.PermissionKeysForRole(role);
            Assert.Contains(EventPermissionMatrix.OrganizationEventsManagePermission, keys);
            Assert.Contains(EventPermissionMatrix.OrganizationEventStaffManagePermission, keys);
        }
        Assert.DoesNotContain(EventPermissionMatrix.OrganizationEventsManagePermission, SeedCatalog.PermissionKeysForRole("org_staff"));
        Assert.DoesNotContain(EventPermissionMatrix.OrganizationEventsManagePermission, SeedCatalog.PermissionKeysForRole("organizer"));
    }

    [Fact]
    public void RoleCheckConstraintListsEveryRole()
    {
        var sql = EventRoleCodes.CheckConstraintSql("role_code");
        foreach (var role in EventRoleCodes.All) Assert.Contains($"'{role}'", sql);
        Assert.Equal([EventRoleCodes.Manager, EventRoleCodes.Scanner], EventRoleCodes.Assignable);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("yes", false)]
    public void FeatureFlagIsOffUnlessExplicitlyTrue(string? value, bool expected)
    {
        var settings = new Dictionary<string, string?>();
        if (value is not null) settings[$"Features:{FeatureNames.EventMembershipV1}"] = value;
        IFeatureFlags flags = new ConfigurationFeatureFlags(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        Assert.Equal(expected, flags.IsEnabled(FeatureNames.EventMembershipV1));
    }

    [Fact]
    public void LeavingAndRejoiningBumpsGenerationWhileSuspensionDoesNot()
    {
        var now = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var row = OrganizationMemberTransition.New(Guid.NewGuid(), Guid.NewGuid(), "active", now);
        Assert.Equal(1, row.MembershipGeneration);
        Assert.Null(row.SuspendedAt);

        var suspended = OrganizationMemberTransition.Apply(row, "suspended", now.AddMinutes(1));
        Assert.Equal(1, suspended.MembershipGeneration);
        Assert.Equal(now.AddMinutes(1), suspended.SuspendedAt);

        var stillSuspended = OrganizationMemberTransition.Apply(suspended, "suspended", now.AddMinutes(2));
        Assert.Equal(now.AddMinutes(1), stillSuspended.SuspendedAt);

        var restored = OrganizationMemberTransition.Apply(stillSuspended, "active", now.AddMinutes(3));
        Assert.Equal(1, restored.MembershipGeneration);
        Assert.Null(restored.SuspendedAt);

        var left = OrganizationMemberTransition.Apply(restored, "left", now.AddMinutes(4));
        Assert.Equal(1, left.MembershipGeneration);

        var rejoined = OrganizationMemberTransition.Apply(left, "active", now.AddMinutes(5));
        Assert.Equal(2, rejoined.MembershipGeneration);
        Assert.Equal(row.RowVersion + 5, rejoined.RowVersion);
    }

    [Fact]
    public async Task LeavingOrganization_PublishesMemberLeftWithGeneration()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        users.Seed(userId, email: "member@example.test", displayName: "Member");
        var orgId = Guid.NewGuid();
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var outbox = new Ticketing.Infrastructure.Outbox.InMemoryOutboxRepository();
        var service = new InMemoryOrganizationMembershipService(store, users, new AllowAllDecisions(), outbox: outbox);
        var actor = Guid.NewGuid();

        var member = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actor);
        var suspended = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("suspended", member.RowVersion), actor);
        Assert.Empty(await outbox.ClaimPendingAsync(10));
        await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", suspended.RowVersion), actor);

        var message = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.Equal(Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.OrganizationMemberLeft, message.EventType);
        var payload = System.Text.Json.JsonSerializer.Deserialize<Ticketing.Core.Contracts.IntegrationEvents.OrganizationMemberLeftIntegrationEvent>(message.PayloadJson)!;
        Assert.Equal((orgId, userId, 1), (payload.OrganizationId, payload.UserId, payload.MembershipGeneration));
    }

    [Fact]
    public async Task MembershipServiceBumpsGenerationOnEveryRejoinPath()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var userId = Guid.NewGuid();
        users.Seed(userId, email: "member@example.test", displayName: "Member");
        var orgId = Guid.NewGuid();
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var service = new InMemoryOrganizationMembershipService(store, users, new AllowAllDecisions());
        var actor = Guid.NewGuid();

        var member = await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actor);
        var left = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", member.RowVersion), actor);
        Assert.Equal(1, store.OrgMembers[(orgId, userId)].MembershipGeneration);

        // Đường 1: quay lại qua UpdateMember.
        var back = await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("active", left.RowVersion), actor);
        Assert.Equal(2, store.OrgMembers[(orgId, userId)].MembershipGeneration);

        // Đường 2: rời rồi được thêm lại qua AddMember.
        await service.UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", back.RowVersion), actor);
        await service.AddMemberAsync(orgId, new AddOrganizationMemberRequest(userId), actor);
        Assert.Equal(3, store.OrgMembers[(orgId, userId)].MembershipGeneration);
    }

    [Fact]
    public void EventMemberKeepsAtLeastOneKnownRoleAndRevokesOnce()
    {
        var now = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var actor = Guid.NewGuid();
        var member = EventMember.CreateInternal(Guid.NewGuid(), Guid.NewGuid(), 1, [EventRoleCodes.Manager, EventRoleCodes.Manager], null, actor, now);
        Assert.Equal([EventRoleCodes.Manager], member.RoleCodes);
        Assert.Equal(EventMemberSources.Internal, member.Source);

        var removed = member.ReplaceRoles([EventRoleCodes.Scanner], actor, now);
        Assert.Equal([EventRoleCodes.Manager], removed);
        Assert.Equal([EventRoleCodes.Scanner], member.RoleCodes);
        Assert.Throws<ArgumentException>(() => member.ReplaceRoles([], actor, now));
        Assert.Throws<ArgumentException>(() => member.ReplaceRoles(["event_owner"], actor, now));

        member.Revoke(EventMemberRevokeReasons.Manual, actor, now.AddHours(1));
        var version = member.RowVersion;
        member.Revoke(EventMemberRevokeReasons.Expired, null, now.AddHours(2));
        Assert.Equal(EventMemberRevokeReasons.Manual, member.RevokeReason);
        Assert.Equal(version, member.RowVersion);
        Assert.True(member.IsExpired(now) is false);
    }

    private sealed class AllowAllDecisions : Ticketing.Core.Contracts.IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
