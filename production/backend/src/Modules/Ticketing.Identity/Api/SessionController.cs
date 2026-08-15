using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Identity.Application;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("/api/v1/session")]
public class SessionController : ControllerBase
{
    private readonly ILogger<SessionController> _logger;
    private readonly SessionService _sessionService;
    private readonly bool _manualJson;

    public SessionController(ILogger<SessionController> logger, SessionService sessionService, IConfiguration config)
    {
        _logger = logger;
        _sessionService = sessionService;
        _manualJson = config.GetValue<bool>("ManualJsonFormatting", false);
    }

    [HttpGet]
    public async Task<IActionResult> GetSession()
    {
        if (Request.Cookies.TryGetValue("ticketing_session", out var sessionId))
        {
            var existing = await _sessionService.GetSessionAsync(sessionId);
            if (existing is not null)
            {
                return SessionPayload(existing);
            }
        }

        var guest = await _sessionService.CreateGuestSessionAsync();
        AppendSessionCookie(guest);
        _logger.LogInformation("New guest session created: {GuestId}", guest.GuestId);
        return SessionPayload(guest);
    }

    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh()
    {
        if (!Request.Cookies.TryGetValue("ticketing_session", out var sessionId))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var refreshed = await _sessionService.RefreshSessionAsync(sessionId);
        if (refreshed is null)
        {
            Response.Cookies.Delete("ticketing_session");
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        AppendSessionCookie(refreshed);
        var response = ApiResponse<object>.Ok(new
        {
            refreshed = true,
            authStrength = refreshed.AuthStrength,
            expiresAt = refreshed.ExpiresAt
        });

        if (_manualJson)
        {
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return Ok(response);
    }

    private IActionResult SessionPayload(SessionData session)
    {
        var principal = _sessionService.GetPrincipalFromSession(session);
        var authenticated = session.AuthStrength == "oidc";
        object payloadData = authenticated
            ? new
            {
                authenticated = true,
                authStrength = session.AuthStrength,
                subject = principal?.FindFirstValue("sub") ?? session.UserId?.ToString("n"),
                userName = principal?.FindFirstValue("preferred_username"),
                roles = principal?.FindAll("roles").Select(c => c.Value).ToArray() ?? [],
                expiresAt = session.ExpiresAt
            }
            : new
            {
                authenticated = false,
                authStrength = "guest",
                guest = new { id = session.GuestId?.ToString("n"), expiresAt = session.ExpiresAt },
                roles = Array.Empty<string>()
            };

        var response = ApiResponse<object>.Ok(payloadData);

        if (_manualJson)
        {
            return Content(System.Text.Json.JsonSerializer.Serialize(response), "application/json");
        }

        return Ok(response);
    }

    private void AppendSessionCookie(SessionData session)
    {
        Response.Cookies.Append("ticketing_session", session.SessionId, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            Expires = session.ExpiresAt.UtcDateTime
        });
    }
}
