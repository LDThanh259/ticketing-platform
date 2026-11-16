using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Ticketing.Identity.Api;
using Ticketing.Identity.Infrastructure;
using Xunit;

public sealed class AdminRolesControllerTests
{
    [Fact]
    public async Task GlobalUserAssignmentEndpointsRejectOrganizationIdsWithoutChangingAssignments()
    {
        var store = new InMemoryRbacStore();
        var users = new InMemoryUserStore(store);
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var otherOrg = Guid.NewGuid();
        users.Seed(actor);
        users.Seed(target);
        store.Organizations[otherOrg] = ("Other", "other", "active");
        var roleId = Guid.NewGuid();
        store.Roles[roleId] = new InMemoryRbacStore.RoleRow(roleId, "global_role", null, "global", false, 1, 1, DateTime.UtcNow, DateTime.UtcNow);
        var permissionId = Guid.NewGuid();
        store.Permissions[permissionId] = new InMemoryRbacStore.PermissionRow(permissionId, "identity.example", "identity", "both", null, DateTime.UtcNow, DateTime.UtcNow);
        var controller = new AdminRolesController(
            new InMemoryRoleService(store),
            new InMemoryPermissionService(store),
            new InMemoryUserRoleService(store, users: users),
            new InMemoryUserPermissionService(store),
            new ConfigurationBuilder().Build());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "test")),
            },
        };

        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() =>
            controller.AssignUserRole(target, new AssignRoleRequest(roleId, otherOrg)));
        await Assert.ThrowsAsync<Ticketing.Core.Exceptions.ValidationException>(() =>
            controller.AssignUserPermission(target, new AssignPermissionRequest(permissionId, otherOrg, "allow")));

        Assert.False(store.UserRolesByUser.TryGetValue(target, out var roleAssignments) && roleAssignments.Count > 0);
        Assert.False(store.UserPermissionsByUser.TryGetValue(target, out var permissionAssignments) && permissionAssignments.Count > 0);
    }
}
