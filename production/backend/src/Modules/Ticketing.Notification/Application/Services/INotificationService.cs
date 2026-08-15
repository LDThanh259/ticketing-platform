using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Service điều phối tạo + gửi thông báo.
/// Không dùng Outbox/MediatR — dispatch trực tiếp trong luồng xử lý,
/// idempotency bằng unique index (NotificationId, Channel) trên NotificationLog.
/// </summary>
public interface INotificationService
{
    Task<NotificationEntity> CreateNotificationAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        NotificationType type,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal);

    Task<NotificationEntity> CreateManualNotificationAsync(
        Guid userId,
        NotificationContent content,
        NotificationType type,
        List<NotificationChannel> channels,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal);

    Task<ScheduledNotification> ScheduleNotificationAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        NotificationType type,
        DateTime scheduledAt,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null);

    /// <summary>
    /// Gửi thông báo đã lên lịch bằng snapshot content (không render lại).
    /// Worker gọi khi đến hạn; đánh dấu Sent khi thành công.
    /// </summary>
    Task<NotificationEntity> SendScheduledNotificationAsync(ScheduledNotification scheduled);

    Task<NotificationPreview> PreviewNotificationAsync(string templateCode, Dictionary<string, object> data);

    Task MarkAsReadAsync(Guid notificationId, Guid userId);

    Task<bool> CancelScheduledNotificationAsync(Guid scheduleId, Guid userId);
}

public class NotificationPreview
{
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailBody { get; set; }
    public string? SmsContent { get; set; }
}
