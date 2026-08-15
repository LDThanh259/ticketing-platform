using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Identity.Domain;

public sealed class OrgMemberHandler : AuthorizationHandler<OrgMemberRequirement>
{
    private readonly IOrgAuthorizationService _orgAuth;

    public OrgMemberHandler(IOrgAuthorizationService orgAuth) => _orgAuth = orgAuth;

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, OrgMemberRequirement requirement)
    {
        // Expect the route to provide an "orgId" value on the HttpContext request route values.
        var httpContext = (context.Resource as Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext)?.HttpContext
                          ?? context.Resource as Microsoft.AspNetCore.Http.HttpContext;

        string? orgId = null;

        if (httpContext is Microsoft.AspNetCore.Http.HttpContext ctx)
        {
            if (ctx.Request.RouteValues.TryGetValue("orgId", out var v)) orgId = v?.ToString();
        }

        if (string.IsNullOrEmpty(orgId))
        {
            // can't evaluate membership without org context; fail authorization
            context.Fail();
            return;
        }

        var userId = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                     ?? context.User?.FindFirst("sub")?.Value;

        if (string.IsNullOrEmpty(userId))
        {
            // unauthenticated
            context.Fail();
            return;
        }

        // Call the org authorization service
        var isMember = await _orgAuth.IsMemberAsync(userId, orgId!);
        if (isMember)
        {
            context.Succeed(requirement);
            return;
        }

        context.Fail();
    }
}
