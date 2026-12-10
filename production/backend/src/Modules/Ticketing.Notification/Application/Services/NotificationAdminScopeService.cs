using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auth;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>Phạm vi dữ liệu mà màn hình thông báo quản trị được phép đọc.</summary>
public enum NotificationAdminScope
{
    /// <summary>Chỉ thông báo của chính người đăng nhập (hộp thư cá nhân).</summary>
    Personal,

    /// <summary>
    /// Thông báo gắn với event thuộc tổ chức người gọi đang hành động
    /// (BTC), cộng chính thông báo của người gọi.
    /// </summary>
    Organization,

    /// <summary>Mọi thông báo trong hệ thống (admin).</summary>
    SystemWide,
}

/// <summary>
/// Resolve phạm vi đọc của màn hình "thông báo đã gửi" ở trang quản trị.
///
/// <para>
/// Trước đây cả list lẫn stats đều lọc cứng <c>UserId == currentUser</c>, nên màn
/// quản trị thực chất là hộp thư cá nhân của admin đang đăng nhập và luôn trống
/// với các thông báo gửi cho người khác. Service này gom quyết định phạm vi về
/// một chỗ để list và stats dùng chung cùng một biểu thức truy vấn — nếu mỗi
/// controller tự suy ra phạm vi, KPI và bảng sẽ lệch nhau ngay khi sửa một nơi.
/// </para>
/// <para>
/// Thứ tự ưu tiên: admin hệ thống (quyền global
/// <see cref="NotificationPermissions.SystemTemplates"/> được hỏi với
/// <c>orgId = null</c> đúng cách seed, hoặc role <c>admin</c> — chỉ khi request
/// không mang tổ chức) thắng tất cả; tiếp theo là BTC đang hành động trong một tổ chức
/// (<c>X-Organization-Id</c> + quyền event trong org đó); còn lại là hộp thư cá
/// nhân. Giá trị org từ header chỉ được tin sau khi Identity xác nhận quyền —
/// không bao giờ dùng header trần để mở rộng phạm vi đọc.
/// </para>
/// </summary>
public sealed class NotificationAdminScopeService(
    INotificationDbContext context,
    IAuthorizationDecisionService permissions,
    ICatalogEventReader events,
    ICurrentUserContext currentUser,
    IHttpContextAccessor httpContextAccessor)
{
    /// <summary>
    /// Biểu thức truy vấn đã áp phạm vi cho người gọi hiện tại. Người gọi vẫn
    /// áp thêm bộ lọc tìm kiếm/loại/trạng thái của riêng mình.
    /// </summary>
    public async Task<IQueryable<NotificationEntity>> GetScopedQueryAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var (scope, eventIds) = await ResolveAsync(userId, cancellationToken);

        var query = context.Notifications.AsNoTracking();
        return scope switch
        {
            NotificationAdminScope.SystemWide => query,
            NotificationAdminScope.Organization => query.Where(n =>
                n.UserId == userId
                || (n.EventId != null && eventIds.Contains(n.EventId.Value))),
            _ => query.Where(n => n.UserId == userId),
        };
    }

    /// <summary>Phạm vi hiệu lực + tập event thuộc org của người gọi (chỉ dùng cho Organization).</summary>
    public async Task<(NotificationAdminScope Scope, IReadOnlyList<Guid> EventIds)> ResolveAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var organizationId = httpContext is null ? null : OrganizationContext.TryRead(httpContext);

        // Quyền quản trị toàn hệ thống CHỈ hợp lệ khi request không mang
        // X-Organization-Id (AuthorizationDecisionService từ chối global-scope
        // khi có orgId) — hỏi với orgId = null, đúng cách các quyền này được seed.
        // Cùng quy tắc áp cho role admin: request đã chọn org thì đó là chế độ
        // BTC của org đó, không mở rộng ngầm thành toàn hệ thống.
        var isSystemAdmin = organizationId is null
            && (currentUser.HasRole("admin")
                || await permissions.HasPermissionAsync(
                    userId, NotificationPermissions.SystemTemplates, orgId: null, cancellationToken));

        if (isSystemAdmin)
        {
            return (NotificationAdminScope.SystemWide, []);
        }

        if (organizationId is { } orgId
            && await permissions.HasPermissionAsync(
                userId, NotificationPermissions.EventTemplates, orgId, cancellationToken))
        {
            var orgEvents = await events.ListByOrganizationAsync(orgId, cancellationToken);
            return (NotificationAdminScope.Organization,
                orgEvents.Select(e => e.EventId).ToList());
        }

        return (NotificationAdminScope.Personal, []);
    }
}
