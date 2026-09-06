using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Ticketing.Identity.Api;

[ApiController]
public sealed class OpenIddictController : ControllerBase
{
    [HttpGet("~/connect/authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("OpenIddict request is missing.");
        var result = await HttpContext.AuthenticateAsync("ticketing_auth");
        if (!result.Succeeded || result.Principal is null)
        {
            var continueUrl = Request.PathBase + Request.Path + Request.QueryString;
            return Challenge(new AuthenticationProperties { RedirectUri = "/auth/login?continueUrl=" + Uri.EscapeDataString(continueUrl) }, "ticketing_auth");
        }

        var subject = result.Principal.FindFirstValue("sub")
            ?? throw new InvalidOperationException("Authenticated account is missing sub.");
        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            OpenIddictConstants.Claims.Name,
            OpenIddictConstants.Claims.Role);
        identity.SetClaim(OpenIddictConstants.Claims.Subject, subject);
        identity.SetClaim(OpenIddictConstants.Claims.Email, result.Principal.FindFirstValue(ClaimTypes.Email));
        identity.SetClaim("acr", result.Principal.FindFirstValue("acr"));
        foreach (var amr in result.Principal.FindAll("amr"))
        {
            identity.AddClaim(new Claim("amr", amr.Value));
        }
        identity.SetScopes(request.GetScopes());
        identity.SetResources("ticketing-api");

        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpGet("~/connect/logout")]
    [HttpPost("~/connect/logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync("ticketing_auth");
        Response.Cookies.Delete("ticketing_auth");
        return SignOut(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
