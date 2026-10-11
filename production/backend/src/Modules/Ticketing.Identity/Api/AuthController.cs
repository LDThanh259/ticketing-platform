using Microsoft.AspNetCore.Mvc;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Identity.Api;

[ApiController]
[Route("/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthServerOptions _authServer;
    private readonly AuthOptions _authOptions;
    private readonly ILogger<AuthController> _logger;

    public AuthController(AuthServerOptions authServer, AuthOptions authOptions, ILogger<AuthController> logger)
    {
        _authServer = authServer;
        _authOptions = authOptions;
        _logger = logger;
    }

    [HttpGet("login")]
    public IActionResult Login([FromServices] SessionService sessionService, [FromQuery] string returnUrl = "/")
    {
        string safeReturnUrl;
        try
        {
            safeReturnUrl = _authOptions.ResolveReturnUrl(returnUrl);
        }
        catch (InvalidOperationException)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        var verifier = Pkce.CreateVerifier();
        var challenge = Pkce.CreateChallenge(verifier);
        var state = Guid.NewGuid().ToString("n");
        var loginState = new OidcLoginState
        {
            CodeVerifier = verifier,
            ReturnUrl = safeReturnUrl,
            State = state
        };

        Response.Cookies.Append(
            "oidc_login",
            OidcLoginStateCodec.Protect(sessionService.LoginStateProtector, loginState),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                MaxAge = TimeSpan.FromMinutes(10)
            });

        var clientId = string.IsNullOrWhiteSpace(_authServer.BffClientId) ? "ticketing-bff" : _authServer.BffClientId;
        var callbackUri = $"{Request.Scheme}://{Request.Host}{_authOptions.CallbackPath}";
        var authorizeEndpoint = new Uri(new Uri(_authServer.Issuer.TrimEnd('/') + "/"), "connect/authorize").ToString();
        var redirect =
            authorizeEndpoint +
            $"?client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(callbackUri)}" +
            "&response_type=code" +
            "&scope=openid%20profile%20email%20offline_access%20ticketing-api" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(challenge)}" +
            "&code_challenge_method=S256";

        _logger.LogInformation("Login redirect with PKCE initiated.");
        return Redirect(redirect);
    }

    [HttpGet("callback")]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromServices] SessionService sessionService)
    {
        if (string.IsNullOrEmpty(code))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        if (!Request.Cookies.TryGetValue("oidc_login", out var protectedState))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        OidcLoginState loginState;
        try
        {
            loginState = OidcLoginStateCodec.Unprotect(sessionService.LoginStateProtector, protectedState);
        }
        catch
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        if (!string.Equals(loginState.State, state, StringComparison.Ordinal))
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError);
        }

        try
        {
            var callbackUri = $"{Request.Scheme}://{Request.Host}{_authOptions.CallbackPath}";
            var session = await sessionService.ExchangeCodeForSessionAsync(code, callbackUri, loginState.CodeVerifier);

            Response.Cookies.Append("ticketing_session", session.SessionId, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Expires = session.ExpiresAt.UtcDateTime
            });
            Response.Cookies.Delete("oidc_login");

            return Redirect(loginState.ReturnUrl);
        }
        catch (BaseException ex)
        {
            return ApiProblem.Result(HttpContext, ex.StatusCode, ex.ErrorCode, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to exchange code");
            return ApiProblem.Result(HttpContext, StatusCodes.Status502BadGateway, BusinessErrorCodes.BadGateway, "Token exchange failed.");
        }
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromServices] SessionService sessionService)
    {
        _logger.LogInformation("Logout requested");
        if (Request.Cookies.TryGetValue("ticketing_session", out var sessionId))
        {
            await sessionService.RevokeSessionAsync(sessionId);
        }

        Response.Cookies.Delete("ticketing_session");
        Response.Cookies.Delete("ticketing_auth");
        Response.Cookies.Delete("XSRF-TOKEN");
        Response.Cookies.Delete("oidc_login");

        var response = ApiResponse<object>.Ok(new { success = true });
        return Ok(response);
    }
}
