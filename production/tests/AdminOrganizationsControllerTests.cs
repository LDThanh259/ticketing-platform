using System.Security.Claims;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Ticketing.Core.Contracts;
using Ticketing.Identity.Api;
using Ticketing.Identity.Infrastructure;
using Xunit;

public sealed class AdminOrganizationsControllerTests
{
    [Theory]
    [InlineData(nameof(AdminOrganizationsController.Create))]
    [InlineData(nameof(AdminOrganizationsController.RestoreOwner))]
    [InlineData(nameof(AdminOrganizationsController.Update))]
    [InlineData(nameof(AdminOrganizationsController.Disable))]
    public void GlobalOrganizationMutationsRequirePrivilegedMfa(string actionName)
    {
        var action = typeof(AdminOrganizationsController).GetMethod(actionName);

        Assert.NotNull(action);
        Assert.Contains(action!.GetCustomAttributes<AuthorizeAttribute>(inherit: true),
            attribute => attribute.Policy == "PrivilegedMfa");
    }

    [Fact]
    public async Task RestoreOwnerRequiresGlobalPermissionAtGlobalScopeAndAuditsSuccess()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var firstOwner = Guid.NewGuid();
        var nextOwner = Guid.NewGuid();
        var actor = Guid.NewGuid();
        users.Seed(firstOwner);
        users.Seed(nextOwner);
        var roleId = Guid.NewGuid();
        store.Roles[roleId] = new InMemoryRbacStore.RoleRow(roleId, "org_owner", null, "organization", true, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var ownerPermissionId = Guid.NewGuid();
        store.Permissions[ownerPermissionId] = new InMemoryRbacStore.PermissionRow(ownerPermissionId, "identity.roles.manage.org", "identity", "organization", null, DateTime.UtcNow, DateTime.UtcNow);
        store.RolePermissions[roleId] = new SortedSet<Guid> { ownerPermissionId };
        var audit = new InMemoryAuditLogService();
        var lifecycle = new InMemoryOrganizationLifecycleService(store, users, audit);
        var org = await lifecycle.CreateAsync(new CreateOrganizationRequest("Legal", "Display", "restore-endpoint", firstOwner), actor);
        store.OrgMembers[(org.Id, firstOwner)] = store.OrgMembers[(org.Id, firstOwner)] with { Status = "left" };
        var memberships = new InMemoryOrganizationMembershipService(store, users, new DecisionService(false));

        var deniedDecisions = new DecisionService(false);
        var denied = CreateController(actor, memberships, lifecycle, deniedDecisions);
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ForbiddenException>(() =>
            denied.RestoreOwner(org.Id, new OrganizationOwnerRequest(nextOwner)));
        Assert.Equal(("identity.organizations.manage.global", (Guid?)null), Assert.Single(deniedDecisions.Checks));

        var conflictingHeaderDecisions = new DecisionService(true);
        var conflictingHeader = CreateController(actor, memberships, lifecycle, conflictingHeaderDecisions, Guid.NewGuid());
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() =>
            conflictingHeader.RestoreOwner(org.Id, new OrganizationOwnerRequest(nextOwner)));
        Assert.Empty(conflictingHeaderDecisions.Checks);
        Assert.False(store.OrgMembers.ContainsKey((org.Id, nextOwner)));

        var allowedDecisions = new DecisionService(true);
        var allowed = CreateController(actor, memberships, lifecycle, allowedDecisions);
        Assert.IsType<OkObjectResult>(await allowed.RestoreOwner(org.Id, new OrganizationOwnerRequest(nextOwner)));
        Assert.Equal(("identity.organizations.manage.global", (Guid?)null), Assert.Single(allowedDecisions.Checks));
        var entry = Assert.Single((await audit.QueryAsync(action: "organization.owner.restore")).Items);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal(org.Id.ToString("N"), entry.TargetId);
    }

    private static AdminOrganizationsController CreateController(
        Guid actor,
        IOrganizationMembershipService memberships,
        IOrganizationLifecycleService lifecycle,
        IAuthorizationDecisionService decisions,
        Guid? headerOrgId = null)
    {
        var controller = new AdminOrganizationsController(memberships, lifecycle, decisions, new ConfigurationBuilder().Build());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "test"))
            }
        };
        if (headerOrgId is { } requestedOrgId) controller.Request.Headers["X-Organization-Id"] = requestedOrgId.ToString();
        return controller;
    }

    private sealed class DecisionService(bool allow) : IAuthorizationDecisionService
    {
        public List<(string PermissionKey, Guid? OrgId)> Checks { get; } = [];
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)
        {
            Checks.Add((permissionKey, orgId));
            return Task.FromResult(allow && permissionKey == "identity.organizations.manage.global" && orgId is null);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new Dictionary<string, IReadOnlyList<string>>());
    }
}
