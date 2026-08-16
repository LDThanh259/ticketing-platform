using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Requirement trống — handler đọc [RequirePermission] từ endpoint metadata.</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement { }

/// <summary>
/// Chạy khi policy "RequirePermission" được kích hoạt. Đọc [RequirePermission] từ
/// endpoint metadata, lấy userId từ claim sub (GUID nội bộ), orgId từ route value
/// "orgId", rồi hỏi IAuthorizationDecisionService (default-deny nếu không đủ quyền).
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

        var orgId = TryReadOrgId(httpContext);
        if (await decisions.HasPermissionAsync(userId, permission, orgId))
        {
            context.Succeed(requirement);
        }
    }

    private static Guid? TryReadOrgId(HttpContext httpContext)
    {
        if (httpContext.Request.RouteValues.TryGetValue("orgId", out var value)
            && Guid.TryParse(value?.ToString(), out var orgId))
        {
            return orgId;
        }

        return null;
    }
}