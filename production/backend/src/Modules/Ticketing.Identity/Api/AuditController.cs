using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Core.Models.Paging;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Authorize(Policy = "RequirePermission")]
[Authorize(Policy = "PrivilegedMfa")]
[Route("/api/v1/identity")]
public class AuditController : ControllerBase
{
    private readonly IAuditLogService _auditLogService;
    private readonly bool _manualJson;

    public AuditController(IAuditLogService auditLogService, IConfiguration config)
    {
        _auditLogService = auditLogService;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet("audit")]
    [RequirePermission("identity.audit.read.global")]
    public async Task<IActionResult> QueryAuditLogs(
        [FromQuery] string? action,
        [FromQuery] Guid? actorUserId,
        [FromQuery] string? targetType,
        [FromQuery] string? targetId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var result = await _auditLogService.QueryAsync(
            action, actorUserId, targetType, targetId, page, pageSize, HttpContext.RequestAborted);
        return OkResponse(ApiResponse<PagedResult<AuditLogEntry>>.Ok(result));
    }

    private IActionResult OkResponse<T>(ApiResponse<T> response) =>
        _manualJson
            ? Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json")
            : Ok(response);
}
