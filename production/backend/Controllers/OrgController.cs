using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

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
            return Unauthorized();
        }

        var userId = User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var isMember = await _orgAuth.IsMemberAsync(userId, orgId);
        if (!isMember)
        {
            // Hide tenant existence - return JSON 404 body
            var notFound = new { error = "tenant_not_found" };
            if (_manualJson)
            {
                var nfJson = System.Text.Json.JsonSerializer.Serialize(notFound);
                return new ContentResult { StatusCode = 404, ContentType = "application/json", Content = nfJson };
            }

            return NotFound(notFound);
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
