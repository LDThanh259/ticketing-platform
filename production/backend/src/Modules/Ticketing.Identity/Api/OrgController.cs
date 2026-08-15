using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("/api/org/{orgId}")]
public class OrgController : ControllerBase
{
    private readonly ILogger<OrgController> _logger;
    private readonly IOrgAuthorizationService _orgAuth;
    private readonly ICurrentUserContext _currentUser;
    private readonly bool _manualJson;

    public OrgController(
        ILogger<OrgController> logger,
        IOrgAuthorizationService orgAuth,
        ICurrentUserContext currentUser,
        IConfiguration config)
    {
        _logger = logger;
        _orgAuth = orgAuth;
        _currentUser = currentUser;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    // Endpoint requiring OrgMember policy
    [HttpGet("resource")]
    [Authorize(Policy = "OrgMember")]
    public IActionResult GetResource(string orgId)
    {
        var response = ApiResponse<object>.Ok(new { orgId, access = "granted" });
        if (_manualJson)
        {
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return Ok(response);
    }

    // Endpoint that hides tenant existence for non-members
    [HttpGet("resource-hidden")]
    public async Task<IActionResult> GetResourceHidden(string orgId)
    {
        if (!_currentUser.IsAuthenticated)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var userIdStr = _currentUser.UserId?.ToString("n") ?? _currentUser.UserEmail;
        if (string.IsNullOrEmpty(userIdStr))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var isMember = await _orgAuth.IsMemberAsync(userIdStr, orgId);
        if (!isMember)
        {
            // Hide tenant existence
            return ApiProblem.Result(HttpContext, StatusCodes.Status404NotFound, BusinessErrorCodes.NotFound, "Tenant not found.");
        }

        var response = ApiResponse<object>.Ok(new { orgId, access = "granted-hidden" });
        if (_manualJson)
        {
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return Ok(response);
    }
}
