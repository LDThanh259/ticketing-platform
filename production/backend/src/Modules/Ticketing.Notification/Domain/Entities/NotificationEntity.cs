namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Aggregate root của module Notification.
/// Lưu nội dung đã render (snapshot) + trạng thái gửi theo từng kênh qua NotificationLog.
/// </summary>
public class NotificationEntity
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? TemplateId { get; private set; }

    /// <summary>
    /// Event mà thông báo thuộc về (nếu có). Null với thông báo hệ thống
    /// (identity, tài khoản...). Cột này là cơ sở để màn hình quản trị lọc
    /// thông báo theo tổ chức sở hữu event cho ban tổ chức — trước đây
    /// eventId chỉ dùng khi resolve template rồi bị vứt bỏ, nên không có
    /// cách nào truy vấn ngược theo event từ bảng Notifications.
    /// </summary>
    public Guid? EventId { get; private set; }
    public NotificationContent Content { get; private set; } = new();
    public NotificationType Type { get; private set; }
    public Dictionary<string, object> Data { get; private set; } = new();
    public string? ActionCode { get; private set; }
    public Dictionary<string, object> Payload { get; private set; } = new();
    public NotificationStatus Status { get; private set; }
    public NotificationPriority Priority { get; private set; }
    public DateTime? ExpiredAt { get; private set; }
    public bool IsRead { get; private set; }
    public DateTime? ReadAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public NotificationTemplate? Template { get; private set; }
    public List<NotificationLog> Logs { get; private set; } = new();
    public List<NotificationAttachment> Attachments { get; private set; } = new();

    private NotificationEntity() { }

    public static NotificationEntity Create(
        Guid userId,
        Guid? templateId,
        NotificationContent content,
        NotificationType type,
        Dictionary<string, object>? data = null,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal,
        DateTime? expiredAt = null,
        Guid? eventId = null)
        => Create(
            Guid.NewGuid(), userId, templateId, content, type, data,
            actionCode, payload, attachments, priority, expiredAt, eventId);

    /// <summary>
    /// Tạo thông báo với Id cho trước. Chỉ dùng cho Id suy ra tất định từ
    /// <c>dedupKey</c> (xem <see cref="NotificationDedupKey"/>) để lần retry gặp lại
    /// đúng hàng cũ thay vì tạo bản ghi trùng.
    /// </summary>
    public static NotificationEntity Create(
        Guid id,
        Guid userId,
        Guid? templateId,
        NotificationContent content,
        NotificationType type,
        Dictionary<string, object>? data = null,
        string? actionCode = null,
        Dictionary<string, object>? payload = null,
        List<NotificationAttachment>? attachments = null,
        NotificationPriority priority = NotificationPriority.Normal,
        DateTime? expiredAt = null,
        Guid? eventId = null)
    {
        var now = DateTime.UtcNow;
        var notification = new NotificationEntity
        {
            Id = id,
            UserId = userId,
            TemplateId = templateId,
            EventId = eventId,
            Content = content ?? new NotificationContent(),
            Type = type,
            Data = data ?? new Dictionary<string, object>(),
            ActionCode = actionCode,
            Payload = payload ?? new Dictionary<string, object>(),
            Attachments = attachments ?? new List<NotificationAttachment>(),
            Status = NotificationStatus.Created,
            Priority = priority,
            ExpiredAt = expiredAt ?? now.AddHours(72),
            IsRead = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        // Fixup FK: attachment được tạo với NotificationId = Guid.Empty trước khi
        // Notification có Id; gán lại Id thật của principal.
        foreach (var attachment in notification.Attachments)
        {
            attachment.AssignNotificationId(notification.Id);
        }

        return notification;
    }

    public void UpdateStatus(NotificationStatus status)
    {
        Status = status;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkAsRead()
    {
        if (IsRead)
        {
            return;
        }

        IsRead = true;
        ReadAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Ghi một dòng log gửi cho một kênh và trả về bản ghi vừa tạo.
    ///
    /// <para><b>Vì sao trả về.</b> Khóa <c>Id</c> do code sinh, không phải do database sinh.
    /// Khi bản ghi mới được thêm vào navigation <see cref="Logs"/> sau khi thông báo đã được
    /// lưu, EF coi nó là một entity ĐÃ TỒN TẠI và sẽ phát UPDATE thay vì INSERT — lần gửi
    /// hỏng bằng lỗi "entity does not exist in the store". Bên gọi phải <c>Add</c> tường
    /// minh bản ghi trả về này; thêm vào navigation một mình là chưa đủ.</para>
    /// </summary>
    public NotificationLog AddLog(
        NotificationChannel channel,
        NotificationLogStatus status,
        string? errorMessage = null,
        object? requestPayload = null,
        object? responsePayload = null,
        int retryCount = 0)
    {
        var log = NotificationLog.Create(
            Id, channel, status, errorMessage, requestPayload, responsePayload, retryCount);

        Logs.Add(log);
        return log;
    }

    public bool IsExpired() => ExpiredAt.HasValue && ExpiredAt.Value < DateTime.UtcNow;

    public bool HasSuccessfulLogForChannel(NotificationChannel channel)
        => Logs.Any(l => l.Channel == channel && l.Status == NotificationLogStatus.Success);

    public string GetTitle(NotificationChannel channel)
        => channel == NotificationChannel.Email
            ? Content.EmailSubject ?? Content.PushTitle ?? string.Empty
            : Content.PushTitle ?? string.Empty;

    public string GetContent(NotificationChannel channel)
        => channel switch
        {
            NotificationChannel.Email => Content.EmailBody ?? Content.PushContent ?? string.Empty,
            NotificationChannel.Sms => Content.SmsContent ?? Content.PushContent ?? string.Empty,
            _ => Content.PushContent ?? string.Empty
        };

    public string? GetImageUrl(NotificationChannel channel)
        => channel == NotificationChannel.Email
            ? Content.EmailImageUrl ?? Content.PushImageUrl
            : Content.PushImageUrl;
}

public enum NotificationStatus
{
    Created = 0,
    Sent = 1,
    Failed = 2,
    Skipped = 3,
    Expired = 4,
    Processing = 5
}

public enum NotificationType
{
    Order = 0,
    Payment = 1,
    System = 2,
    Promotion = 3,
    Security = 4
}

public enum NotificationPriority
{
    Low = 0,
    Normal = 1,
    High = 2
}



