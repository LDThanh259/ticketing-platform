using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Requirement trống — handler đọc [RequirePermission] từ endpoint metadata.</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement { }

/// <summary>
/// Chạy khi policy "RequirePermission" được kích hoạt. Đọc [RequirePermission] từ
/// endpoint metadata, lấy userId từ claim sub (GUID nội bộ), organization từ
/// X-Organization-Id cho permission organization-scoped, rồi hỏi
/// IAuthorizationDecisionService (default-deny nếu không đủ quyền).
/// </summary>
public sealed class PermissionAuthorizationHandler(IAuthorizationDecisionService decisions) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.Resource is not HttpContext httpContext)
        {
            return;
        }

        var permission = httpContext.GetEndpoint()?.Metadata.GetMetadata<RequirePermissionAttribute>()?.Permission;
        if (string.IsNullOrWhiteSpace(permission))
        {
            context.Succeed(requirement);
            return;
        }

        var sub = context.User.FindFirst("sub")?.Value ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var userId))
        {
            return;
        }

        var orgId = OrganizationContext.TryRead(httpContext);

        if (await decisions.HasPermissionAsync(userId, permission, orgId))
        {
            context.Succeed(requirement);
        }
    }

}

public static class OrganizationContext
{
    public const string HeaderName = "X-Organization-Id";

    public static Guid? TryRead(HttpContext httpContext)
    {
        if (httpContext.Request.Headers.TryGetValue(HeaderName, out var header)
            && Guid.TryParse(header.FirstOrDefault(), out var orgId))
        {
            return orgId;
        }

        if (httpContext.Request.RouteValues.TryGetValue("orgId", out var value)
            && Guid.TryParse(value?.ToString(), out orgId))
        {
            return orgId;
        }

        return null;
    }
}
