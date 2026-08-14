using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/api/v1/session")]
public class SessionController : ControllerBase
{
    private readonly ILogger<SessionController> _logger;
    private readonly bool _manualJson;

    public SessionController(ILogger<SessionController> logger, IConfiguration config)
    {
        _logger = logger;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet]
    public IActionResult GetSession()
    {
        if (User?.Identity?.IsAuthenticated ?? false)
        {
            var payload = new
            {
                authenticated = true,
                subject = User.FindFirstValue("sub"),
                userName = User.FindFirstValue("preferred_username"),
                roles = User.FindAll("roles").Select(c => c.Value).ToArray()
            };

            if (_manualJson)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(payload);
                return Content(json, "application/json");
            }

            return Ok(payload);
        }

        // Create a guest session primitive
        var guestId = Guid.NewGuid().ToString("n");
        var expiresAt = DateTimeOffset.UtcNow.AddHours(6);
        _logger.LogInformation("New guest session created: {GuestId}", guestId);

        var guestPayload = new
        {
            authenticated = false,
            guest = new { id = guestId, expiresAt }
        };

        if (_manualJson)
        {
            var guestJson = System.Text.Json.JsonSerializer.Serialize(guestPayload);
            return Content(guestJson, "application/json");
        }

        return Ok(guestPayload);
    }

    [HttpPost("refresh")]
    public IActionResult Refresh()
    {
        // Scaffold: refresh session or token; for guests rotate expiry
        if (User?.Identity?.IsAuthenticated ?? false)
        {
            var ok = new { refreshed = true };
            if (_manualJson) return Content(System.Text.Json.JsonSerializer.Serialize(ok), "application/json");
            return Ok(ok);
        }

        var newExpiry = DateTimeOffset.UtcNow.AddHours(6);
        var resp = new { refreshed = true, guestExpiry = newExpiry };
        if (_manualJson) return Content(System.Text.Json.JsonSerializer.Serialize(resp), "application/json");
        return Ok(resp);
    }
}
