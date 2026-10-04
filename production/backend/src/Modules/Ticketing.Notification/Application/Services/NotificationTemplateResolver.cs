using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// <see cref="INotificationTemplateResolver"/> — đọc DB mỗi lần dispatch.
/// Không cache: cấu hình vừa lưu phải có hiệu lực ngay cho lần gửi kế tiếp.
/// </summary>
public sealed class NotificationTemplateResolver : INotificationTemplateResolver
{
    private readonly INotificationDbContext _context;

    public NotificationTemplateResolver(INotificationDbContext context) => _context = context;

    public async Task<NotificationTemplateResolution> ResolveAsync(
        string notificationKey,
        Guid? eventId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notificationKey))
        {
            return NotificationTemplateResolution.None;
        }

        // Thông báo hệ thống: CHỉ cấu hình hệ thống. Không áp template sự kiện.
        if (eventId is not { } scopeEventId)
        {
            var system = await LoadAsync(
                notificationKey, NotificationTemplateScope.System, eventId: null, cancellationToken);
            return Evaluate(system, NotificationTemplateSource.System);
        }

        // 1. Template riêng của ban tổ chức cho đúng event.
        var eventSpecific = await LoadAsync(
            notificationKey, NotificationTemplateScope.EventSpecific, scopeEventId, cancellationToken);
        if (eventSpecific is not null)
        {
            return Evaluate(eventSpecific, NotificationTemplateSource.EventSpecific);
        }

        // 2. Ban tổ chức chưa cấu hình key này → template mặc định của admin.
        var eventDefault = await LoadAsync(
            notificationKey, NotificationTemplateScope.EventDefault, eventId: null, cancellationToken);
        if (eventDefault is not null)
        {
            return Evaluate(eventDefault, NotificationTemplateSource.EventDefault);
        }

        // 3. Không có cấu hình hợp lệ ở hai tầng → caller xử lý theo fallback có sẵn.
        return NotificationTemplateResolution.None;
    }

    private Task<NotificationTemplate?> LoadAsync(
        string notificationKey,
        NotificationTemplateScope scope,
        Guid? eventId,
        CancellationToken cancellationToken) =>
        _context.NotificationTemplates
            .Include(t => t.Versions)
            .FirstOrDefaultAsync(
                t => t.Code == notificationKey && t.Scope == scope && t.EventId == eventId,
                cancellationToken);

    /// <summary>
    /// Dòng cấu hình đã tồn tại thì IsActive = false là quyết định có chủ ý của người
    /// quản trị: KHÔNG gửi key này, KHÔNG fallback xuống tầng dưới.
    /// </summary>
    private static NotificationTemplateResolution Evaluate(
        NotificationTemplate? template,
        NotificationTemplateSource source) =>
        template is null
            ? NotificationTemplateResolution.None
            : template.IsActive
                ? NotificationTemplateResolution.FromTemplate(template, source)
                : NotificationTemplateResolution.SuppressedByConfig;
}