using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Ticketing.Api.Middleware;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/api/org/{orgId}")]
public class OrgController : ControllerBase
{
    private readonly ILogger<OrgController> _logger;
    private readonly Services.IOrgAuthorizationService _orgAuth;
    private readonly bool _manualJson;

    public OrgController(ILogger<OrgController> logger, Services.IOrgAuthorizationService orgAuth, IConfiguration config)
    {
        _logger = logger;
        _orgAuth = orgAuth;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    // Endpoint that requires OrgMember policy — will return 401 if unauthenticated, 403 if authenticated but not a member
    [HttpGet("resource")]
    [Authorize(Policy = "OrgMember")]
    public IActionResult GetResource(string orgId)
    {
        var payload = new { orgId, access = "granted" };
        if (_manualJson)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            return Content(json, "application/json");
        }

        return Ok(payload);
    }

    // Endpoint that hides tenant existence for non-members: returns 401 if unauthenticated, 404 if authenticated but not member
    [HttpGet("resource-hidden")]
    public async Task<IActionResult> GetResourceHidden(string orgId)
    {
        if (!(User?.Identity?.IsAuthenticated ?? false))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, "unauthorized");
        }

        var userId = User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, "unauthorized");

        var isMember = await _orgAuth.IsMemberAsync(userId, orgId);
        if (!isMember)
        {
            // Hide tenant existence; the status-code page emits Problem Details.
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, "not_found", "Tenant not found.");
        }

        var payload = new { orgId, access = "granted-hidden" };
        if (_manualJson)
        {
            var payloadJson = System.Text.Json.JsonSerializer.Serialize(payload);
            return Content(payloadJson, "application/json");
        }

        return Ok(payload);
    }
}
