using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace Ticketing.Infrastructure.Middleware;

public sealed class CsrfMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IReadOnlySet<string> _trustedOrigins;
    private const string CookieName = "XSRF-TOKEN";
    private const string HeaderName = "X-XSRF-TOKEN";

    public CsrfMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;

        // Trusted origins = same deployment plus every origin explicitly allowed
        // by the CORS policy. The SPA legitimately lives on a *different origin*
        // (e.g. http://localhost:5173 → http://localhost:5000, different port),
        // so a hard "must match backend origin" check would 403 every real
        // cross-origin browser mutation before the CSRF double-submit is even
        // validated — this was the actual cause of the PATCH 403 + CORS error.
        var configured = configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];
        var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "http://localhost:5173",
            "http://localhost:5174"
        };
        foreach (var origin in configured)
        {
            if (!string.IsNullOrWhiteSpace(origin))
            {
                trusted.Add(Normalize(origin));
            }
        }

        _trustedOrigins = trusted;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Exempt safe methods
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || HttpMethods.IsOptions(context.Request.Method) || HttpMethods.IsTrace(context.Request.Method))
        {
            // Ensure a client-visible token cookie exists for double-submit
            if (!context.Request.Cookies.ContainsKey(CookieName))
            {
                var token = GenerateToken();
                context.Response.Cookies.Append(CookieName, token, new CookieOptions { HttpOnly = false, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/" });
            }

            await _next(context);
            return;
        }

        // Exempt only non-browser protocol/backchannel endpoints that cannot use
        // the browser double-submit contract.
        // /hubs (SignalR negotiate + WS handshake) cũng phải miễn: browser client không
        // gửi được custom header X-XSRF-TOKEN cho negotiate/websocket, bảo vệ thực nằm ở
        // [Authorize] trên hub + cookie SameSite (đề án availability SignalR).
        // /internal/* là backchannel server-to-server, không có cookie của trình duyệt để
        // double-submit; bảo vệ thật nằm ở [Authorize]/role + loopback + chặn ở ingress.
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/health")
            || path.StartsWith("/hubs")
            || path.StartsWith("/internal")
            || path.Equals("/connect/token", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/connect/revocation", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/payments/webhooks/paypal", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/payments/webhooks/vnpay/ipn", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // Reject untrusted cross-origin browser requests before token validation
        if (!IsTrustedRequest(context))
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

    private bool IsTrustedRequest(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        var referer = context.Request.Headers.Referer.ToString();
        var expected = $"{context.Request.Scheme}://{context.Request.Host}".TrimEnd('/');

        // Origin is present on all CORS requests (browser fetch/XHR). It must be
        // the API's own origin or an explicitly allowed CORS origin.
        if (!string.IsNullOrWhiteSpace(origin)
            && !IsTrustedOrigin(origin, expected))
        {
            return false;
        }

        // Referer is present on browser navigations/forms. Its authority must be
        // trusted too.
        if (!string.IsNullOrWhiteSpace(referer))
        {
            if (!Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
            {
                return false;
            }

            var authority = refererUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            if (!string.Equals(authority, expected, StringComparison.OrdinalIgnoreCase)
                && !_trustedOrigins.Contains(authority))
            {
                return false;
            }
        }

        // No Origin/Referer (curl, tests, server-to-server) → fall through to the
        // double-submit token check, which is the actual CSRF defence.
        return true;
    }

    private bool IsTrustedOrigin(string origin, string expected)
    {
        var normalized = Normalize(origin);
        return string.Equals(normalized, expected, StringComparison.OrdinalIgnoreCase)
            || _trustedOrigins.Contains(normalized);
    }

    private static string Normalize(string origin) =>
        origin.TrimEnd('/').ToLowerInvariant();

    private static string GenerateToken()
    {
        var bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }
}
