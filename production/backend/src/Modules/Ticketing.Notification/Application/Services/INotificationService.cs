using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Domain.Exceptions;
using Ticketing.Notification.Application.Interfaces;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Service điều phối tạo + gửi thông báo.
/// Không dùng Outbox/MediatR — dispatch trực tiếp trong luồng xử lý,
/// idempotency bằng unique index (NotificationId, Channel) trên NotificationLog.
/// </summary>
public interface INotificationService
{
    /// <param name="eventId">
    /// Phạm vi sự kiện dùng để chọn template tại thời điểm dispatch (xem
    /// <see cref="INotificationTemplateResolver"/>). Bỏ trống = thông báo hệ thống,
    /// chỉ đọc cấu hình hệ thống.
    /// </param>
    /// <exception cref="NotificationSuppressedException">
    /// Người quản trị đã tắt chủ động key này trong phạm vi — không gửi, không fallback.
    /// </exception>
    /// <exception cref="NotificationDeliveryFailedException">
    /// Ít nhất một kênh gửi hỏng do lỗi provider. Thông báo đã được lưu kèm log
    /// <c>Failed</c>; gọi lại với CÙNG <paramref name="dedupKey"/> sẽ chỉ gửi lại
    /// những kênh chưa thành công, không tạo bản ghi trùng.
    /// </exception>
    /// <param name="dedupKey">
    /// Khoá nghiệp vụ ổn định cho thông báo này (vd <c>payment.confirmed:{messageId}:buyer</c>).
    /// Bắt buộc với mọi đường gọi qua outbox/RabbitMQ: nó biến lần retry thành
    /// "gửi lại kênh hỏng" thay vì "tạo thông báo mới". Bỏ trống thì mỗi lần gọi tạo
    /// một thông báo mới — chỉ dùng cho thông báo thủ công, một lần, không retry.
    /// </param>
    Task<NotificationEntity> CreateNotificationAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        NotificationType type,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal,
        Guid? eventId = null,
        string? dedupKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ghi nhận một email hệ thống đã được gửi thành công vào danh sách thông báo
    /// đã gửi của trang quản trị, mà KHÔNG gửi thêm một email nào nữa.
    /// Dùng cho các luồng identity (xác thực/quên mật khẩu/đổi mật khẩu) vốn chỉ
    /// gửi email thuần tới người dùng — trước đây không tạo bản ghi nên màn hình
    /// quản trị luôn rỗng với các sự kiện này. Gọi lặp lại với cùng
    /// <paramref name="dedupKey"/> là idempotent: trả về bản ghi cũ.
    /// </summary>
    Task<NotificationEntity> RecordSentEmailAsync(
        Guid userId,
        Guid? templateId,
        string subject,
        string body,
        Dictionary<string, object>? data,
        NotificationType type,
        string dedupKey,
        CancellationToken cancellationToken = default);

    /// <summary>Delivers mandatory booking tickets by email, bypassing preferences and template channel flags.</summary>
    Task SendEssentialEmailAsync(
        Guid userId,
        string templateCode,
        Dictionary<string, object> data,
        Guid eventId,
        string dedupKey,
        IReadOnlyList<EmailAttachment> qrImages,
        CancellationToken cancellationToken = default,
        Guid? eventBannerMediaId = null,
        string? recipientEmail = null);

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
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal);

    /// <summary>
    /// Gửi thông báo đã lên lịch bằng snapshot content (không render lại).
    /// Worker gọi khi đến hạn; đánh dấu Sent khi thành công.
    /// </summary>
    Task<NotificationEntity> SendScheduledNotificationAsync(ScheduledNotification scheduled);

    Task<NotificationPreview> PreviewNotificationAsync(string templateCode, Dictionary<string, object> data);

    Task MarkAsReadAsync(Guid notificationId, Guid userId);

    Task<ScheduledNotificationCancellationResult> CancelScheduledNotificationAsync(Guid scheduleId, Guid userId);
}

public enum ScheduledNotificationCancellationResult
{
    Cancelled,
    NotFound,
    NotPending
}

public class NotificationPreview
{
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? EmailSubject { get; set; }
    public string? EmailBody { get; set; }
    public string? SmsContent { get; set; }
}
