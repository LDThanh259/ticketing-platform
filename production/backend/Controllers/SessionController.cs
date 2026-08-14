using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/api/v1/session")]
public class SessionController : ControllerBase
{
    private readonly ILogger<SessionController> _logger;

    public SessionController(ILogger<SessionController> logger) => _logger = logger;

    [HttpGet]
    public IActionResult GetSession()
    {
        if (User?.Identity?.IsAuthenticated ?? false)
        {
            return Ok(new
            {
                authenticated = true,
                subject = User.FindFirstValue("sub"),
                userName = User.FindFirstValue("preferred_username"),
                roles = User.FindAll("roles").Select(c => c.Value).ToArray()
            });
        }

        // Create a guest session primitive
        var guestId = Guid.NewGuid().ToString("n");
        var expiresAt = DateTimeOffset.UtcNow.AddHours(6);
        _logger.LogInformation("New guest session created: {GuestId}", guestId);

        return Ok(new
        {
            authenticated = false,
            guest = new { id = guestId, expiresAt }
        });
    }

    [HttpPost("refresh")]
    public IActionResult Refresh()
    {
        // Scaffold: refresh session or token; for guests rotate expiry
        if (User?.Identity?.IsAuthenticated ?? false)
        {
            return Ok(new { refreshed = true });
        }

        var newExpiry = DateTimeOffset.UtcNow.AddHours(6);
        return Ok(new { refreshed = true, guestExpiry = newExpiry });
    }
}
