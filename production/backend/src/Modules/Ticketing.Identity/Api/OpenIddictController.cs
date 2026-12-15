using System.Security.Claims;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Ticketing.Identity.Application;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Identity.Api;

[ApiController]
public sealed class OpenIddictController : ControllerBase
{
    [HttpGet("~/connect/authorize")]
    public async Task<IActionResult> Authorize(
        [FromServices] SessionService sessions,
        [FromServices] AuthOptions authOptions,
        [FromServices] IConfiguration configuration)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("OpenIddict request is missing.");
        var result = await HttpContext.AuthenticateAsync("ticketing_auth");
        var pipeline = request.ClientId == "ticketbox-pipeline";
        if (pipeline && (request.RedirectUri != "http://127.0.0.1:48763/callback"
            || request.CodeChallengeMethod != "S256" || request.Scope != "ticketing-api"
            || string.IsNullOrWhiteSpace(request.State)))
            return BadRequest();
        if (!result.Succeeded || result.Principal is null)
        {
            // The SPA restarts OIDC after credential/MFA login; it does not resume an
            // authorize URL. Preserve only the original BFF destination, never protocol state.
            var target = "/";
            if (Request.Cookies.TryGetValue("oidc_login", out var payload))
            {
                try
                {
                    var state = OidcLoginStateCodec.Unprotect(sessions.LoginStateProtector, payload);
                    if (string.Equals(state.State, request.State, StringComparison.Ordinal))
                    {
                        var returnUrl = authOptions.ResolveReturnUrl(state.ReturnUrl);
                        if (Url.IsLocalUrl(returnUrl))
                        {
                            target = returnUrl;
                        }
                        else
                        {
                            var absolute = new Uri(returnUrl, UriKind.Absolute);
                            target = absolute.PathAndQuery + absolute.Fragment;
                        }
                    }
                }
                catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException
                    or System.Text.Json.JsonException or InvalidOperationException or UriFormatException)
                {
                    // Invalid protected state starts a fresh login at the home page.
                }
            }

            var frontend = new Uri(configuration["Frontend:BaseUrl"]
                ?? $"{Request.Scheme}://{Request.Host}", UriKind.Absolute);
            if (pipeline)
                target = "/connect/authorize" + Request.QueryString;
            return Redirect(new Uri(frontend, "/auth").GetLeftPart(UriPartial.Path)
                + "?redirect=" + Uri.EscapeDataString(target));
        }

        var subject = result.Principal.FindFirstValue("sub")
            ?? result.Principal.FindFirstValue("external_subject")
            ?? throw new InvalidOperationException("Authenticated account is missing sub.");
        if (pipeline)
        {
            var consent = ConfirmPipeline(sessions, subject, result.Principal.FindFirstValue(ClaimTypes.Email));
            if (consent != null) return consent;
        }
        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            OpenIddictConstants.Claims.Name,
            OpenIddictConstants.Claims.Role);

        var destinations = new[]
        {
            OpenIddictConstants.Destinations.AccessToken,
            OpenIddictConstants.Destinations.IdentityToken
        };

        void AddClaimWithDestinations(string type, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                var claim = new Claim(type, value);
                claim.SetDestinations(destinations);
                identity.AddClaim(claim);
            }
        }

        AddClaimWithDestinations(OpenIddictConstants.Claims.Subject, subject);
        AddClaimWithDestinations("internal_user_id", result.Principal.FindFirstValue("sub") ?? subject);
        AddClaimWithDestinations(OpenIddictConstants.Claims.Email, result.Principal.FindFirstValue(ClaimTypes.Email));
        AddClaimWithDestinations("auth_strength", result.Principal.FindFirstValue("auth_strength"));
        AddClaimWithDestinations("acr", result.Principal.FindFirstValue("acr"));

        foreach (var amr in result.Principal.FindAll("amr"))
        {
            AddClaimWithDestinations("amr", amr.Value);
        }

        foreach (var role in result.Principal.FindAll("roles").Concat(result.Principal.FindAll(ClaimTypes.Role)))
        {
            AddClaimWithDestinations("roles", role.Value);
        }

        identity.SetScopes(request.GetScopes());
        identity.SetResources("ticketing-api");

        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private IActionResult? ConfirmPipeline(SessionService sessions, string subject, string? email)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
        var protector = sessions.LoginStateProtector.CreateProtector("pipeline-consent", subject)
            .ToTimeLimitedDataProtector();
        var query = Request.QueryString.Value!;
        if (Request.Query.TryGetValue("confirm", out var proof))
        {
            try
            {
                if (proof.Count == 1 && query == protector.Unprotect(proof.ToString()) + "&confirm=" + proof)
                    return null;
            }
            catch (System.Security.Cryptography.CryptographicException) { }
            return BadRequest("Xác nhận không hợp lệ hoặc đã hết hạn. Hãy chạy lại login.");
        }
        var link = "/connect/authorize" + query + "&confirm=" + protector.Protect(query, TimeSpan.FromMinutes(5));
        var cancel = "http://127.0.0.1:48763/callback?error=access_denied&state="
            + Uri.EscapeDataString(Request.Query["state"].ToString());
        return Content($"""
            <!doctype html><html lang="vi"><meta charset="utf-8"><title>Vemoi · Ticketbox Pipeline</title>
            <main><h1>Cho phép Ticketbox Pipeline truy cập Vemoi?</h1>
            <p>Tài khoản <strong>{WebUtility.HtmlEncode(email ?? subject)}</strong></p>
            <p>Công cụ trên máy này có thể đọc và thay đổi dữ liệu API theo quyền tài khoản.
            Chỉ tiếp tục nếu bạn vừa chạy lệnh login trên máy này.</p>
            <p><a href="{WebUtility.HtmlEncode(link)}">Cho phép truy cập</a> ·
            <a href="{WebUtility.HtmlEncode(cancel)}">Từ chối</a></p></main></html>
            """, "text/html; charset=utf-8");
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
