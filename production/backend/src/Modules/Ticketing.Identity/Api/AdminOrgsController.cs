using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Contracts;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

/// <summary>
/// Role and permission assignment is scoped to the org in the route and an
/// existing member. Adding or removing users is reserved for global
/// organization administrators.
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
    private readonly IAuthorizationDecisionService _decisions;
    private readonly bool _manualJson;

    public AdminOrgsController(
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        IOrganizationMembershipService memberships,
        IAuthorizationDecisionService decisions,
        IConfiguration config)
    {
        _userRoles = userRoles;
        _userPermissions = userPermissions;
        _memberships = memberships;
        _decisions = decisions;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet]
    public async Task<IActionResult> ListMembers(Guid orgId)
    {
        await EnsureCanViewMembersAsync(orgId);
        return OkResponse(ApiResponse<IReadOnlyList<OrganizationMemberDto>>.Ok(await _memberships.ListMembersAsync(orgId, HttpContext.RequestAborted)));
    }

    [HttpGet("candidates")]
    public async Task<IActionResult> ListCandidates(Guid orgId)
    {
        await EnsureGlobalOrganizationManagerAsync();
        return OkResponse(ApiResponse<IReadOnlyList<OrganizationUserCandidateDto>>.Ok(await _memberships.ListUserCandidatesAsync(orgId, HttpContext.RequestAborted)));
    }

    [HttpPost]
    public async Task<IActionResult> AddMember(Guid orgId, [FromBody] AddOrganizationMemberRequest request)
    {
        await EnsureGlobalOrganizationManagerAsync();
        return OkResponse(ApiResponse<OrganizationMemberDto>.Ok(await _memberships.AddMemberAsync(orgId, request, HttpContext.RequestAborted)));
    }

    [HttpPatch("{userId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> UpdateMember(Guid orgId, Guid userId, [FromBody] UpdateOrganizationMemberRequest request) => OkResponse(ApiResponse<OrganizationMemberDto>.Ok(await _memberships.UpdateMemberAsync(orgId, userId, request, HttpContext.RequestAborted)));

    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> DeleteMember(Guid orgId, Guid userId, [FromQuery] int rowVersion)
    {
        await EnsureGlobalOrganizationManagerAsync();
        await _memberships.RemoveMemberAsync(orgId, userId, rowVersion, HttpContext.RequestAborted);
        return NoContent();
    }

    [HttpGet("{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> GetMemberRoles(Guid orgId, Guid userId)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
        var assignments = await _userRoles.ListForUserAsync(userId, HttpContext.RequestAborted);
        var orgRoles = assignments.Where(a => a.OrgId == orgId).ToList();
        return OkResponse(ApiResponse<IReadOnlyList<UserRoleAssignment>>.Ok(orgRoles));
    }

    [HttpPost("{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> AssignMemberRole(Guid orgId, Guid userId, [FromBody] AssignRoleRequest request)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
        await _userRoles.AssignAsync(userId, request.RoleId, orgId, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, roleId = request.RoleId, assigned = true }));
    }

    [HttpDelete("{userId:guid}/roles/{roleId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> RemoveMemberRole(Guid orgId, Guid userId, Guid roleId)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
        await _userRoles.RemoveAsync(userId, roleId, orgId, HttpContext.RequestAborted, ActorUserId());
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, roleId, removed = true }));
    }

    [HttpGet("{userId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> GetMemberPermissions(Guid orgId, Guid userId)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
        var overrides = await _userPermissions.ListAtScopeAsync(userId, orgId, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<UserPermissionAssignment>>.Ok(overrides));
    }

    [HttpPost("{userId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> AssignMemberPermission(Guid orgId, Guid userId, [FromBody] AssignPermissionRequest request)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
        await _userPermissions.AssignAsync(userId, request.PermissionId, orgId, request.Effect, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { orgId, userId, permissionId = request.PermissionId, effect = request.Effect, assigned = true }));
    }

    [HttpDelete("{userId:guid}/permissions/{permissionId:guid}")]
    [RequirePermission("identity.roles.manage.org")]
    public async Task<IActionResult> RemoveMemberPermission(Guid orgId, Guid userId, Guid permissionId)
    {
        await EnsureOrganizationMemberAsync(orgId, userId);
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

    private async Task EnsureGlobalOrganizationManagerAsync()
    {
        if (!await _decisions.HasPermissionAsync(ActorUserId(), "identity.organizations.manage.global", null, HttpContext.RequestAborted))
        {
            throw new ForbiddenException();
        }
    }

    private async Task EnsureCanViewMembersAsync(Guid orgId)
    {
        var actor = ActorUserId();
        if (await _decisions.HasPermissionAsync(actor, "identity.organizations.read.global", null, HttpContext.RequestAborted)
            || await _decisions.HasPermissionAsync(actor, "identity.organizations.manage.global", null, HttpContext.RequestAborted)
            || await _decisions.HasPermissionAsync(actor, "identity.roles.manage.org", orgId, HttpContext.RequestAborted))
        {
            return;
        }

        throw new ForbiddenException();
    }

    private async Task EnsureOrganizationMemberAsync(Guid orgId, Guid userId)
    {
        if (!await _memberships.IsMemberAsync(orgId, userId, HttpContext.RequestAborted))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found.");
        }
    }

    private IActionResult OkResponse<T>(ApiResponse<T> response) =>
        _manualJson
            ? new JsonResult(response)
            : Ok(response);
}
