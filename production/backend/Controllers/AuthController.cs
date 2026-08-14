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
    public IActionResult Callback([FromQuery] string code, [FromQuery] string state)
    {
        // Scaffold: in production exchange code for tokens
        if (string.IsNullOrEmpty(code))
        {
            return BadRequest(new { error = "Missing code" });
        }

        // For now redirect to return URL or root
        _logger.LogInformation("Auth callback scaffold received code={Code}", code);
        return Redirect(state ?? "/");
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        // Scaffold: call token revocation and clear cookies if any
        _logger.LogInformation("Logout requested (scaffold).");
        Response.Cookies.Delete("XSRF-TOKEN");
        return Ok(new { success = true });
    }
}
