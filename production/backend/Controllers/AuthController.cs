using Microsoft.AspNetCore.Mvc;

namespace Ticketing.Api.Controllers;

[ApiController]
[Route("/auth")]
public class AuthController : ControllerBase
{
    private readonly JwtOptions _jwt;
    private readonly ILogger<AuthController> _logger;

    public AuthController(JwtOptions jwt, ILogger<AuthController> logger)
    {
        _jwt = jwt;
        _logger = logger;
    }

    [HttpGet("login")]
    public IActionResult Login([FromQuery] string returnUrl = "/")
    {
        // In a real implementation this would redirect to Keycloak with OIDC/PKCE params
        _logger.LogInformation("Login requested, redirecting to identity provider (scaffold)");
        var redirect = $"{_jwt.Authority.TrimEnd('/')}/protocol/openid-connect/auth?client_id=spa&redirect_uri={Uri.EscapeDataString(returnUrl)}&response_type=code";
        return Redirect(redirect);
    }

    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string code, [FromQuery] string state, [FromServices] Ticketing.Api.Services.SessionService sessionService)
    {
        // Exchange code for tokens and create a server-side session
        if (string.IsNullOrEmpty(code))
        {
            return BadRequest(new { error = "Missing code" });
        }

        _logger.LogInformation("Exchanging code for session");

        try
        {
            var redirectUri = state ?? "/";
            var session = await sessionService.ExchangeCodeForSessionAsync(code, redirectUri);

            // set session cookie (HttpOnly, Secure)
            Response.Cookies.Append("ticketing_session", session.SessionId, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = session.ExpiresAt.UtcDateTime
            });

            return Redirect(redirectUri);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to exchange code");
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Token exchange failed" });
        }
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromServices] Ticketing.Api.Services.SessionService sessionService)
    {
        _logger.LogInformation("Logout requested");
        if (Request.Cookies.TryGetValue("ticketing_session", out var sessionId))
        {
            await sessionService.RevokeSessionAsync(sessionId);
        }

        Response.Cookies.Delete("ticketing_session");
        Response.Cookies.Delete("XSRF-TOKEN");
        return Ok(new { success = true });
    }
}
