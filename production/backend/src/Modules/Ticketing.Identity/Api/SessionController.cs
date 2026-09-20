using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("/api/v1/session")]
public class SessionController : ControllerBase
{
    private readonly ILogger<SessionController> _logger;
    private readonly SessionService _sessionService;
    private readonly IPermissionCache _permissionCache;
    private readonly MfaOptions _mfaOptions;
    private readonly bool _manualJson;

    public SessionController(
        ILogger<SessionController> logger,
        SessionService sessionService,
        IPermissionCache permissionCache,
        MfaOptions mfaOptions,
        IConfiguration config)
    {
        _logger = logger;
        _sessionService = sessionService;
        _permissionCache = permissionCache;
        _mfaOptions = mfaOptions;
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
                return await SessionPayloadAsync(existing);
            }
        }

        var guest = await _sessionService.CreateGuestSessionAsync();
        AppendSessionCookie(guest);
        _logger.LogInformation("New guest session created: {GuestId}", guest.GuestId);
        return await SessionPayloadAsync(guest);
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
            if (_sessionService.LastRefreshFailure is SessionRefreshFailure.IdpRefreshFailed)
            {
                return ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.BadGateway, "Identity provider is temporarily unavailable.");
            }

            if (_sessionService.LastRefreshFailure is SessionRefreshFailure.SessionNotFound or SessionRefreshFailure.UserBlocked or SessionRefreshFailure.RefreshTokenMissing or SessionRefreshFailure.InvalidRefreshToken)
            {
                Response.Cookies.Delete("ticketing_session");
            }

            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, _sessionService.LastRefreshFailure == SessionRefreshFailure.UserBlocked ? BusinessErrorCodes.UserBlocked : BusinessErrorCodes.Unauthorized);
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
            return new JsonResult(response);
        }

        return Ok(response);
    }

    private async Task<IActionResult> SessionPayloadAsync(SessionData session)
    {
        var principal = _sessionService.GetPrincipalFromSession(session);
        var authenticated = session.AuthStrength == "oidc";
        IReadOnlyList<string> permissions = Array.Empty<string>();

        if (authenticated && session.UserId is not null)
        {
            var permSet = await _permissionCache.GetUserPermissionSetAsync(session.UserId.Value, null);
            permissions = permSet.Effects
                .Where(kv => kv.Value.Contains("allow", StringComparer.OrdinalIgnoreCase) && !kv.Value.Contains("deny", StringComparer.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
        }

        var evidence = principal is not null ? AuthenticationStrengthEvaluator.Evaluate(principal, _mfaOptions) : null;
        var amr = principal?.FindAll("amr").Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>();
        var acr = principal?.FindFirstValue("acr");

        object payloadData = authenticated
            ? new
            {
                authenticated = true,
                authStrength = session.AuthStrength,
                isMfa = evidence?.IsStrong ?? false,
                amr,
                acr,
                subject = principal?.FindFirstValue("sub") ?? session.UserId?.ToString("n"),
                userName = principal?.FindFirstValue("preferred_username"),
                roles = principal?.FindAll("roles").Select(c => c.Value).ToArray() ?? [],
                permissions,
                expiresAt = session.ExpiresAt
            }
            : new
            {
                authenticated = false,
                authStrength = "guest",
                isMfa = false,
                amr = Array.Empty<string>(),
                acr = (string?)null,
                guest = new { id = session.GuestId?.ToString("n"), expiresAt = session.ExpiresAt },
                roles = Array.Empty<string>(),
                permissions = Array.Empty<string>()
            };

        return OkResponse(ApiResponse<object>.Ok(payloadData));
    }

    private IActionResult OkResponse<T>(ApiResponse<T> response) =>
        _manualJson
            ? new JsonResult(response)
            : Ok(response);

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
