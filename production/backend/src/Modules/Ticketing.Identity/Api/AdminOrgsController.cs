using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

/// <summary>
/// Org-scoped member assignment endpoints. Each action is checked against the
/// org in the route (orgId is read by PermissionAuthorizationHandler), so the
/// caller needs identity.roles.manage.org granted at that org scope — a global
/// identity.roles.manage.global does NOT bypass this (Phase 0/7 scope rule).
/// Org-scoped permission assignment uses the same org role-management
/// permission because there is no org-scoped permission-management permission.
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/orgs/{orgId:guid}/members")]
public class AdminOrgsController : ControllerBase
{
    private readonly IUserRoleService _userRoles;
    private readonly IUserPermissionService _userPermissions;
    private readonly IOrganizationMembershipService _memberships;
    private readonly bool _manualJson;

    public AdminOrgsController(
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        IOrganizationMembershipService memberships,
        IConfiguration config)
    {
        _userRoles = userRoles;
        _userPermissions = userPermissions;
        _memberships = memberships;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> ListMembers(Guid orgId) => OkResponse(ApiResponse<IReadOnlyList<OrganizationMemberDto>>.Ok(await _memberships.ListMembersAsync(orgId, HttpContext.RequestAborted)));

    [HttpGet("candidates")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> ListCandidates(Guid orgId) => OkResponse(ApiResponse<IReadOnlyList<OrganizationUserCandidateDto>>.Ok(await _memberships.ListUserCandidatesAsync(orgId, HttpContext.RequestAborted)));

    [HttpPost]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> AddMember(Guid orgId, [FromBody] AddOrganizationMemberRequest request) => OkResponse(ApiResponse<OrganizationMemberDto>.Ok(await _memberships.AddMemberAsync(orgId, request, HttpContext.RequestAborted)));

    [HttpPatch("{userId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> UpdateMember(Guid orgId, Guid userId, [FromBody] UpdateOrganizationMemberRequest request) => OkResponse(ApiResponse<OrganizationMemberDto>.Ok(await _memberships.UpdateMemberAsync(orgId, userId, request, HttpContext.RequestAborted)));

    [HttpDelete("{userId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> DeleteMember(Guid orgId, Guid userId, [FromQuery] int rowVersion) { await _memberships.RemoveMemberAsync(orgId, userId, rowVersion, HttpContext.RequestAborted); return NoContent(); }

    [HttpGet("{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> GetMemberRoles(Guid orgId, Guid userId)
    {
        var assignments = await _userRoles.ListForUserAsync(userId, HttpContext.RequestAborted);
        var orgRoles = assignments.Where(a => a.OrgId == orgId).ToList();
        return OkResponse(ApiResponse<IReadOnlyList<UserRoleAssignment>>.Ok(orgRoles));
    }

    [HttpPost("{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> AssignMemberRole(Guid orgId, Guid userId, [FromBody] AssignRoleRequest request)
    {
        await _userRoles.AssignAsync(userId, request.RoleId, orgId, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, roleId = request.RoleId, assigned = true }));
    }

    [HttpDelete("{userId:guid}/roles/{roleId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> RemoveMemberRole(Guid orgId, Guid userId, Guid roleId)
    {
        await _userRoles.RemoveAsync(userId, roleId, orgId, HttpContext.RequestAborted, ActorUserId());
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, roleId, removed = true }));
    }

    [HttpGet("{userId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> GetMemberPermissions(Guid orgId, Guid userId)
    {
        var overrides = await _userPermissions.ListAtScopeAsync(userId, orgId, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<UserPermissionAssignment>>.Ok(overrides));
    }

    [HttpPost("{userId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> AssignMemberPermission(Guid orgId, Guid userId, [FromBody] AssignPermissionRequest request)
    {
        await _userPermissions.AssignAsync(userId, request.PermissionId, orgId, request.Effect, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, permissionId = request.PermissionId, effect = request.Effect, assigned = true }));
    }

    [HttpDelete("{userId:guid}/permissions/{permissionId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> RemoveMemberPermission(Guid orgId, Guid userId, Guid permissionId)
    {
        await _userPermissions.RemoveAsync(userId, permissionId, orgId, HttpContext.RequestAborted, ActorUserId());
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, permissionId, removed = true }));
    }

    private Guid ActorUserId()
    {
        var sub = User.FindFirst("sub")?.Value;
        if (sub is null || !Guid.TryParse(sub, out var userId))
        {
            throw new UnauthorizedException(BusinessErrorCodes.Unauthorized);
        }

        return userId;
    }

    private IActionResult OkResponse<T>(ApiResponse<T> response) =>
        _manualJson
            ? new JsonResult(response)
            : Ok(response);
}
