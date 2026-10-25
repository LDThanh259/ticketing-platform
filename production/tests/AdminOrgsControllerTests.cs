using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Identity.Api;
using Ticketing.Identity.Infrastructure;
using Xunit;

public sealed class AdminOrgsControllerTests
{
    [Fact]
    public async Task OrganizationReaderCanListMembersWithoutSeeingLeftMemberships()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var actor = Guid.NewGuid();
        var activeUser = Guid.NewGuid();
        var leftUser = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(actor);
        users.Seed(activeUser, email: "member@example.test", displayName: "Member");
        users.Seed(leftUser, email: "left@example.test", displayName: "Former member");
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        store.AddOrgMember(orgId, activeUser, "active");
        store.AddOrgMember(orgId, leftUser, "left");
        var decisions = new DecisionService((key, scope) => key == "identity.users.read.org" && scope == orgId);
        var controller = CreateController(actor, store, users, decisions);

        var result = await controller.ListMembers(orgId);

        var response = Assert.IsType<ApiResponse<IReadOnlyList<OrganizationMemberDto>>>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(activeUser, Assert.Single(response.Data!).UserId);
        Assert.Equal(("identity.users.read.org", (Guid?)orgId), Assert.Single(decisions.Checks.Where(check => check.PermissionKey == "identity.users.read.org")));
    }

    [Fact]
    public async Task OrgReaderCannotCallGlobalCandidateOrAddOperations()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        users.Seed(actor);
        users.Seed(target);
        store.Organizations[orgId] = ("Test org", "test-org", "active");
        var controller = CreateController(actor, store, users,
            new DecisionService((key, scope) => key == "identity.users.read.org" && scope == orgId));

        await Assert.ThrowsAsync<ForbiddenException>(() => controller.ListCandidates(orgId));
        await Assert.ThrowsAsync<ForbiddenException>(() => controller.AddMember(orgId, new AddOrganizationMemberRequest(target)));

        Assert.False(store.OrgMembers.ContainsKey((orgId, target)));
    }

    [Fact]
    public async Task AssignmentBodyAndOrganizationHeaderMustMatchRouteAndCannotMutateOtherOrg()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var routeOrgId = Guid.NewGuid();
        var otherOrgId = Guid.NewGuid();
        users.Seed(actor);
        users.Seed(target);
        store.AddOrgMember(routeOrgId, target, "active");
        var role = Guid.NewGuid();
        store.Roles[role] = new InMemoryRbacStore.RoleRow(role, "org_role", null, "organization", false, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var controller = CreateController(actor, store, users, new DecisionService((_, _) => true));

        var bodyError = await Assert.ThrowsAsync<ValidationException>(() =>
            controller.AssignMemberRole(routeOrgId, target, new AssignRoleRequest(role, otherOrgId)));
        Assert.Equal(1001, bodyError.ErrorCode);
        Assert.Empty(store.UserRolesByUser);

        controller.Request.Headers["X-Organization-Id"] = otherOrgId.ToString();
        var headerError = await Assert.ThrowsAsync<ValidationException>(() =>
            controller.AssignMemberRole(routeOrgId, target, new AssignRoleRequest(role)));
        Assert.Equal(1001, headerError.ErrorCode);
        Assert.Empty(store.UserRolesByUser);
    }

    private static AdminOrgsController CreateController(
        Guid actor,
        InMemoryRbacStore store,
        InMemoryUserStore users,
        IAuthorizationDecisionService decisions)
    {
        var controller = new AdminOrgsController(
            new InMemoryUserRoleService(store, users: users),
            new InMemoryUserPermissionService(store),
            new InMemoryOrganizationMembershipService(store, users, decisions),
            decisions,
            new ConfigurationBuilder().Build());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "test")),
            },
        };
        return controller;
    }

    private sealed class DecisionService(Func<string, Guid?, bool> allow) : IAuthorizationDecisionService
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
