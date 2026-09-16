using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Ticketing.Identity.Application;

namespace Ticketing.Identity;

public sealed class SessionAuthenticationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SessionService _sessionService;

    public SessionAuthenticationMiddleware(RequestDelegate next, SessionService sessionService)
    {
        _next = next;
        _sessionService = sessionService;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue("ticketing_session", out var sessionId))
        {
            SessionData? session;
            try
            {
                session = await _sessionService.GetSessionAsync(sessionId);
            }
            catch (CryptographicException)
            {
                // A key-ring rotation invalidates old opaque sessions. Treat them
                // as expired so login/logout can recover instead of returning 500.
                session = null;
                context.Response.Cookies.Delete("ticketing_session");
            }
            if (session != null)
            {
                var principal = _sessionService.GetPrincipalFromSession(session);
                if (principal != null)
                {
                    context.User = principal;
                }
            }
        }

        await _next(context);
    }
}
