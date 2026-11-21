using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

/// <summary>
/// Role/permission administration and global user assignment endpoints.
/// Permissions:
///   identity.roles.manage.global       — role CRUD + role-permission binding
///   identity.permissions.manage.global — permission CRUD + global user permission assignment
/// Global user role/permission assignment creates entries with org_id = NULL;
/// org-scoped assignment lives under /api/v1/orgs/{orgId}/members/... (see AdminOrgsController).
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/identity")]
public class AdminRolesController : ControllerBase
{
    private readonly IRoleService _roles;
    private readonly IPermissionService _permissions;
    private readonly IUserRoleService _userRoles;
    private readonly IUserPermissionService _userPermissions;
    private readonly bool _manualJson;

    public AdminRolesController(
        IRoleService roles,
        IPermissionService permissions,
        IUserRoleService userRoles,
        IUserPermissionService userPermissions,
        IConfiguration config)
    {
        _roles = roles;
        _permissions = permissions;
        _userRoles = userRoles;
        _userPermissions = userPermissions;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet("roles")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> ListRoles([FromQuery] string? scope)
    {
        var roles = await _roles.ListAsync(scope, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<RoleDto>>.Ok(roles));
    }

    [HttpPost("roles")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request)
    {
        var role = await _roles.CreateAsync(request, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<RoleDto>.Ok(role));
    }

    [HttpPut("roles/{id:guid}")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request)
    {
        var role = await _roles.UpdateAsync(id, request, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<RoleDto>.Ok(role));
    }

    [HttpDelete("roles/{id:guid}")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> DeleteRole(Guid id)
    {
        await _roles.DeleteAsync(id, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { deleted = true }));
    }

    [HttpGet("permissions")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> ListPermissions()
    {
        var permissions = await _permissions.ListAsync(HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<PermissionDto>>.Ok(permissions));
    }

    [HttpPost("permissions")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> CreatePermission([FromBody] CreatePermissionRequest request)
    {
        var permission = await _permissions.CreateAsync(request, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<PermissionDto>.Ok(permission));
    }

    [HttpPut("permissions/{id:guid}")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> UpdatePermission(Guid id, [FromBody] UpdatePermissionRequest request)
    {
        var permission = await _permissions.UpdateAsync(id, request, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<PermissionDto>.Ok(permission));
    }

    [HttpDelete("permissions/{id:guid}")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> DeletePermission(Guid id)
    {
        await _permissions.DeleteAsync(id, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { deleted = true }));
    }

    [HttpGet("roles/{roleId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> GetRolePermissions(Guid roleId)
    {
        var snapshot = await _roles.GetPermissionSnapshotAsync(roleId, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<string>>.Ok(snapshot.PermissionKeys));
    }

    [HttpPost("roles/{roleId:guid}/permissions")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> AddRolePermission(Guid roleId, [FromBody] AssignPermissionRequest request)
    {
        await _roles.AddPermissionAsync(roleId, request.PermissionId, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { roleId, permissionId = request.PermissionId, added = true }));
    }

    [HttpDelete("roles/{roleId:guid}/permissions/{permissionId:guid}")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> RemoveRolePermission(Guid roleId, Guid permissionId)
    {
        await _roles.RemovePermissionAsync(roleId, permissionId, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { roleId, permissionId, removed = true }));
    }

    [HttpGet("users/{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> GetUserRoles(Guid userId)
    {
        var assignments = await _userRoles.ListForUserAsync(userId, HttpContext.RequestAborted);
        var globalRoles = assignments.Where(a => a.OrgId == null).ToList();
        return OkResponse(ApiResponse<IReadOnlyList<UserRoleAssignment>>.Ok(globalRoles));
    }

    [HttpPost("users/{userId:guid}/roles")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> AssignUserRole(Guid userId, [FromBody] AssignRoleRequest request)
    {
        if (request.OrgId is not null)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Global user role assignment cannot specify an organization ID.");
        await _userRoles.AssignAsync(userId, request.RoleId, null, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { userId, roleId = request.RoleId, assigned = true }));
    }

    [HttpDelete("users/{userId:guid}/roles/{roleId:guid}")]
    [RequirePermission("identity.roles.manage.global")]
    public async Task<IActionResult> RemoveUserRole(Guid userId, Guid roleId)
    {
        await _userRoles.RemoveAsync(userId, roleId, null, HttpContext.RequestAborted, ActorUserId());
        return OkResponse(ApiResponse<object>.Ok(new { userId, roleId, removed = true }));
    }

    [HttpGet("users/{userId:guid}/permissions")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> GetUserPermissions(Guid userId)
    {
        var overrides = await _userPermissions.ListAtScopeAsync(userId, null, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<UserPermissionAssignment>>.Ok(overrides));
    }

    [HttpPost("users/{userId:guid}/permissions")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> AssignUserPermission(Guid userId, [FromBody] AssignPermissionRequest request)
    {
        if (request.OrgId is not null)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Global user permission assignment cannot specify an organization ID.");
        await _userPermissions.AssignAsync(userId, request.PermissionId, null, request.Effect, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<object>.Ok(new { userId, permissionId = request.PermissionId, effect = request.Effect, assigned = true }));
    }

    [HttpDelete("users/{userId:guid}/permissions/{permissionId:guid}")]
    [RequirePermission("identity.permissions.manage.global")]
    public async Task<IActionResult> RemoveUserPermission(Guid userId, Guid permissionId)
    {
        await _userPermissions.RemoveAsync(userId, permissionId, null, HttpContext.RequestAborted, ActorUserId());
        return OkResponse(ApiResponse<object>.Ok(new { userId, permissionId, removed = true }));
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
