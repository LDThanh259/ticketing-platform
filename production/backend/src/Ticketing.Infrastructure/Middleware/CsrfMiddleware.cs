using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace Ticketing.Infrastructure.Middleware;

public sealed class CsrfMiddleware
{
    private readonly RequestDelegate _next;
    private const string CookieName = "XSRF-TOKEN";
    private const string HeaderName = "X-XSRF-TOKEN";

    public CsrfMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        // Exempt safe methods
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || HttpMethods.IsOptions(context.Request.Method) || HttpMethods.IsTrace(context.Request.Method))
        {
            // Ensure a client-visible token cookie exists for double-submit
            if (!context.Request.Cookies.ContainsKey(CookieName))
            {
                var token = GenerateToken();
                context.Response.Cookies.Append(CookieName, token, new CookieOptions { HttpOnly = false, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax });
            }

            await _next(context);
            return;
        }

        // Exempt health and auth endpoints
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/health") || path.StartsWith("/auth") || path.StartsWith("/api/v1/session"))
        {
            await _next(context);
            return;
        }

        // Reject cross-origin browser requests before token validation
        if (!IsSameOrigin(context))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, BusinessErrorCodes.Forbidden, "Cross-origin request rejected.");
            return;
        }

        // For state changing requests require header matching cookie (double submit)
        if (!context.Request.Headers.TryGetValue(HeaderName, out var headerValue))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Missing CSRF header.");
            return;
        }

        if (!context.Request.Cookies.TryGetValue(CookieName, out var cookieValue))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "Missing CSRF cookie.");
            return;
        }

        var headerStr = headerValue.ToString() ?? string.Empty;
        var cookieStr = cookieValue ?? string.Empty;
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(headerStr), System.Text.Encoding.UTF8.GetBytes(cookieStr)))
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden, BusinessErrorCodes.CsrfInvalid, "Invalid CSRF token.");
            return;
        }

        await _next(context);
    }

    private static bool IsSameOrigin(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        var referer = context.Request.Headers.Referer.ToString();
        var expected = $"{context.Request.Scheme}://{context.Request.Host}".TrimEnd('/');

        if (!string.IsNullOrWhiteSpace(origin)
            && !string.Equals(origin.TrimEnd('/'), expected, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(referer))
        {
            if (!Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
            {
                return false;
            }

            var authority = refererUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            if (!string.Equals(authority, expected, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string GenerateToken()
    {
        var bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }
}
