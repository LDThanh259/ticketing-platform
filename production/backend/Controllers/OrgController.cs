using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/api/org/{orgId}")]
public class OrgController : ControllerBase
{
    private readonly ILogger<OrgController> _logger;
    private readonly Services.IOrgAuthorizationService _orgAuth;

    public OrgController(ILogger<OrgController> logger, Services.IOrgAuthorizationService orgAuth)
    {
        _logger = logger;
        _orgAuth = orgAuth;
    }

    // Endpoint that requires OrgMember policy — will return 401 if unauthenticated, 403 if authenticated but not a member
    [HttpGet("resource")]
    [Authorize(Policy = "OrgMember")]
    public IActionResult GetResource(string orgId)
    {
        // Return plain text to avoid JSON serialization issues in TestServer
        return Content($"access=granted;org={orgId}", "text/plain");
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
            // Hide tenant existence - return plain text 404 to avoid JSON formatting in test host
            return new ContentResult { StatusCode = 404, ContentType = "text/plain", Content = "Not Found" };
        }

        return Content($"access=granted-hidden;org={orgId}", "text/plain");
    }
}
