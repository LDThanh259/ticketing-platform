using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("/api/v1/session")]
public class SessionController : ControllerBase
{
    private readonly ILogger<SessionController> _logger;
    private readonly SessionService _sessionService;
    private readonly IAuthorizationDecisionService _authorization;
    private readonly MfaOptions _mfaOptions;
    private readonly bool _manualJson;

    public SessionController(
        ILogger<SessionController> logger,
        SessionService sessionService,
        IAuthorizationDecisionService authorization,
        MfaOptions mfaOptions,
        IConfiguration config)
    {
        _logger = logger;
        _sessionService = sessionService;
        _authorization = authorization;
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
            _logger.LogInformation("Session refresh rejected: session cookie is missing. TraceId={TraceId}", HttpContext.TraceIdentifier);
            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, BusinessErrorCodes.Unauthorized);
        }

        var refreshResult = await _sessionService.RefreshSessionWithStatusAsync(sessionId);
        var refreshed = refreshResult.Session;
        if (refreshed is null)
        {
            _logger.LogInformation("Session refresh returned {StatusCode}. Failure={Failure} TraceId={TraceId}",
                refreshResult.Failure is SessionRefreshFailure.IdpRefreshFailed ? 503 : 401,
                refreshResult.Failure, HttpContext.TraceIdentifier);
            if (refreshResult.Failure is SessionRefreshFailure.IdpRefreshFailed)
            {
                return ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.BadGateway, "Identity provider is temporarily unavailable.");
            }

            if (refreshResult.Failure is SessionRefreshFailure.SessionNotFound or SessionRefreshFailure.UserBlocked or SessionRefreshFailure.RefreshTokenMissing or SessionRefreshFailure.InvalidRefreshToken)
            {
                Response.Cookies.Delete("ticketing_session");
                await _sessionService.RevokeSessionAsync(sessionId, HttpContext.RequestAborted);
            }

            return ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, refreshResult.Failure == SessionRefreshFailure.UserBlocked ? BusinessErrorCodes.UserBlocked : BusinessErrorCodes.Unauthorized);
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
            var global = await _authorization.CollectPermissionEffectsAsync(session.UserId.Value, null, HttpContext.RequestAborted);
            var currentOrg = OrganizationContext.TryRead(HttpContext);
            var scoped = currentOrg is { } org
                ? await _authorization.CollectPermissionEffectsAsync(session.UserId.Value, org, HttpContext.RequestAborted)
                : new Dictionary<string, IReadOnlyList<string>>();
            var effects = global.Concat(scoped)
                .GroupBy(kv => kv.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key,
                    group => group.SelectMany(kv => kv.Value).ToArray(),
                    StringComparer.Ordinal);
            var allowed = new List<string>();
            foreach (var key in effects.Keys)
            {
                var allowedGlobally = await _authorization.HasPermissionAsync(
                    session.UserId.Value, key, null, HttpContext.RequestAborted);
                var allowedInOrganization = currentOrg is { } organization
                    && await _authorization.HasPermissionAsync(
                        session.UserId.Value, key, organization, HttpContext.RequestAborted);
                if (allowedGlobally || allowedInOrganization)
                {
                    allowed.Add(key);
                }
            }
            permissions = allowed.OrderBy(key => key, StringComparer.Ordinal).ToList();
        }

        var evidence = principal is not null ? AuthenticationStrengthEvaluator.Evaluate(principal, _mfaOptions) : null;
        var amr = principal?.FindAll("amr").Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>();
        var acr = principal?.FindFirstValue("acr");
        var privilegedMfaRequired = _mfaOptions.Enabled && _mfaOptions.RequireForPrivilegedActions;

        object payloadData = authenticated
            ? new
            {
                authenticated = true,
                authStrength = session.AuthStrength,
                isMfa = evidence?.IsStrong ?? false,
                privilegedMfaRequired,
                amr,
                acr,
                subject = principal?.FindFirstValue("sub") ?? session.UserId?.ToString("n"),
                userName = principal?.FindFirstValue("preferred_username"),
                // Fallback cho tên hiển thị khi hồ sơ (/api/v1/account/profile) không tải được.
                email = principal?.FindFirstValue("email"),
                roles = principal?.FindAll("roles").Select(c => c.Value).ToArray() ?? [],
                permissions,
                expiresAt = session.ExpiresAt
            }
            : new
            {
                authenticated = false,
                authStrength = "guest",
                isMfa = false,
                privilegedMfaRequired,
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
