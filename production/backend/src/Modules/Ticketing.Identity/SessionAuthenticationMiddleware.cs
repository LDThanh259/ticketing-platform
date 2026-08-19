using System.Security.Claims;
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
            var session = await _sessionService.GetSessionAsync(sessionId);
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
