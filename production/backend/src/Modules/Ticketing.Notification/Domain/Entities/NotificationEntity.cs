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
        DateTime? expiredAt = null)
    {
        var now = DateTime.UtcNow;
        var notification = new NotificationEntity
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TemplateId = templateId,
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

    public void AddLog(
        NotificationChannel channel,
        NotificationLogStatus status,
        string? errorMessage = null,
        object? requestPayload = null,
        object? responsePayload = null,
        int retryCount = 0)
    {
        Logs.Add(NotificationLog.Create(
            Id, channel, status, errorMessage, requestPayload, responsePayload, retryCount));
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



