using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using Ticketing.Infrastructure.Auth;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Requirement trống — handler đọc [RequirePermission] từ endpoint metadata.</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement { }

/// <summary>
/// Chạy khi policy "RequirePermission" được kích hoạt. Đọc [RequirePermission] từ
/// endpoint metadata, lấy userId từ claim sub (GUID nội bộ), organization từ route orgId
/// hoặc X-Organization-Id cho permission organization-scoped, rồi hỏi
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

        var permission = httpContext.GetEndpoint()?.Metadata
            .GetMetadata<Ticketing.Core.Contracts.RequirePermissionAttribute>()?.Permission;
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

        if (httpContext.Features.Get<TicketboxImportOwner>() is { } owner)
        {
            if (orgId != owner.OrganizationId) return;
            userId = owner.UserId;
        }

        if (await decisions.HasPermissionAsync(userId, permission, orgId))
        {
            context.Succeed(requirement);
            return;
        }

        if (await HasEventPermissionAsync(httpContext, userId))
        {
            context.Succeed(requirement);
        }
    }

    /// <summary>
    /// Nhân sự sự kiện không có quyền tổ chức cũ: cho qua khi endpoint khai
    /// <see cref="Ticketing.Core.Contracts.EventAccess.EventPermissionAttribute"/>, flag bật và người
    /// dùng có quyền đó trên đúng sự kiện của route. Flag tắt thì không đổi gì.
    /// </summary>
    private static async Task<bool> HasEventPermissionAsync(HttpContext httpContext, Guid userId)
    {
        var metadata = httpContext.GetEndpoint()?.Metadata
            .GetMetadata<Ticketing.Core.Contracts.EventAccess.EventPermissionAttribute>();
        if (metadata is null) return false;
        var services = httpContext.RequestServices;
        if (services.GetService<Ticketing.Core.Abstractions.IFeatureFlags>()?.IsEnabled(Ticketing.Core.Abstractions.FeatureNames.EventMembershipV1) != true)
            return false;
        var evaluator = services.GetService<Ticketing.Core.Contracts.EventAccess.IEventAccessEvaluator>();
        if (evaluator is null) return false;
        if (string.IsNullOrEmpty(metadata.RouteKey))
        {
            return OrganizationContext.TryRead(httpContext) is Guid organizationId
                && (await evaluator.AccessibleEventIdsAsync(userId, organizationId, metadata.Permission, httpContext.RequestAborted)).Count > 0;
        }
        if (!Guid.TryParse(httpContext.GetRouteValue(metadata.RouteKey)?.ToString(), out var routeId)) return false;

        Guid? eventId = routeId;
        if (metadata.Kind != Ticketing.Core.Contracts.EventAccess.EventRouteKind.Event)
        {
            var resolver = services.GetService<Ticketing.Core.Contracts.EventAccess.IEventRouteResolver>();
            eventId = resolver is null ? null : await resolver.ResolveEventIdAsync(metadata.Kind, routeId, httpContext.RequestAborted);
        }
        return eventId is Guid id && await evaluator.CanAsync(userId, id, metadata.Permission, httpContext.RequestAborted);
    }

}
