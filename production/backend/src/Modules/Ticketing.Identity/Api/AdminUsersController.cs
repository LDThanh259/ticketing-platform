using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

/// <summary>
/// Admin user management endpoints. Every action requires a permission at the
/// global scope (org-scoped user lifecycle is intentionally not exposed yet):
///   identity.users.read.global    — list/get
///   identity.users.create.global  — create user
///   identity.users.update.global  — patch + revoke-sessions + confirm-email
///   identity.users.lock.global    — lock/unlock
///   identity.users.ban.global     — ban/unban/disable/enable
/// </summary>
[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/identity/users")]
public class AdminUsersController : ControllerBase
{
    private readonly IUserAdminService _users;
    private readonly bool _manualJson;

    public AdminUsersController(IUserAdminService users, IConfiguration config)
    {
        _users = users;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet]
    [RequirePermission("identity.users.read.global")]
    public async Task<IActionResult> List()
    {
        var users = await _users.ListAsync(HttpContext.RequestAborted);
        return OkResponse(ApiResponse<IReadOnlyList<UserDto>>.Ok(users));
    }

    [HttpGet("search")]
    [RequirePermission("identity.users.read.global")]
    public async Task<IActionResult> Search(
        [FromQuery] string? query,
        [FromQuery] string? status,
        [FromQuery] string sort = "created",
        [FromQuery] bool descending = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        if (query?.Length > 200 || status is not (null or "active" or "locked" or "banned" or "disabled") ||
            sort is not ("name" or "failed" or "lastLogin" or "created") || page < 1 || pageSize is < 1 or > 100)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        var result = await _users.SearchAsync(query?.Trim() ?? "", status ?? "", sort, descending, page, pageSize, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserSearchResult>.Ok(result));
    }

    [HttpPost]
    [RequirePermission("identity.users.create.global")]
    public async Task<IActionResult> Create([FromBody] UserCreateRequest request)
    {
        var user = await _users.CreateByAdminAsync(
            request.Email,
            request.Password,
            request.DisplayName,
            ActorUserId(),
            HttpContext.RequestAborted);
        return CreatedAtAction(nameof(Get), new { id = user.Id }, ApiResponse<UserDto>.Ok(user));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("identity.users.read.global")]
    public async Task<IActionResult> Get(Guid id)
    {
        var user = await _users.GetAsync(id, HttpContext.RequestAborted);
        return user is null
            ? ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, BusinessErrorCodes.UserNotFound)
            : OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission("identity.users.update.global")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UserUpdateRequest request)
    {
        var user = await _users.UpdateAsync(id, request, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/lock")]
    [RequirePermission("identity.users.lock.global")]
    public async Task<IActionResult> Lock(Guid id, [FromBody] UserLockRequest request)
    {
        if (request.DurationMinutes <= 0)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "DurationMinutes must be positive.");
        }

        var user = await _users.LockAsync(id, TimeSpan.FromMinutes(request.DurationMinutes), request.Reason, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/unlock")]
    [RequirePermission("identity.users.lock.global")]
    public async Task<IActionResult> Unlock(Guid id)
    {
        var user = await _users.UnlockAsync(id, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/ban")]
    [RequirePermission("identity.users.ban.global")]
    public async Task<IActionResult> Ban(Guid id, [FromBody] UserReasonRequest? request)
    {
        var user = await _users.BanAsync(id, request?.Reason, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/unban")]
    [RequirePermission("identity.users.ban.global")]
    public async Task<IActionResult> Unban(Guid id)
    {
        var user = await _users.UnbanAsync(id, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/disable")]
    [RequirePermission("identity.users.ban.global")]
    public async Task<IActionResult> Disable(Guid id, [FromBody] UserReasonRequest? request)
    {
        var user = await _users.DisableAsync(id, request?.Reason, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/enable")]
    [RequirePermission("identity.users.ban.global")]
    public async Task<IActionResult> Enable(Guid id)
    {
        var user = await _users.EnableAsync(id, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/confirm-email")]
    [RequirePermission("identity.users.update.global")]
    public async Task<IActionResult> ConfirmEmailManually(Guid id)
    {
        var user = await _users.ConfirmEmailManuallyAsync(id, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
    }

    [HttpPost("{id:guid}/revoke-sessions")]
    [RequirePermission("identity.users.update.global")]
    public async Task<IActionResult> RevokeSessions(Guid id)
    {
        var user = await _users.RevokeSessionsAsync(id, ActorUserId(), HttpContext.RequestAborted);
        return OkResponse(ApiResponse<UserDto>.Ok(user));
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
