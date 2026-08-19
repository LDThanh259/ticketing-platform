namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Thông báo được lên lịch gửi vào tương lai.
/// Lưu nội dung đã render (snapshot) — worker dùng snapshot này khi đến hạn,
/// không render lại từ template.
/// </summary>
public class ScheduledNotification
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid TemplateId { get; private set; }
    public NotificationContent Content { get; private set; } = new();
    public Dictionary<string, object> Data { get; private set; } = new();
    public NotificationType Type { get; private set; }
    public DateTime ScheduledAt { get; private set; }
    public string Timezone { get; private set; } = "UTC";
    public string RetryConfig { get; private set; } = string.Empty;
    public int MaxRetries { get; private set; }
    public ScheduledNotificationStatus Status { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    private ScheduledNotification() { }

    public static ScheduledNotification Create(
        Guid userId,
        Guid templateId,
        NotificationContent content,
        NotificationType type,
        DateTime scheduledAt,
        string timezone = "UTC",
        int maxRetries = 3,
        Dictionary<string, object>? data = null)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TemplateId = templateId,
            Content = content ?? new NotificationContent(),
            Type = type,
            ScheduledAt = scheduledAt,
            Timezone = timezone,
            MaxRetries = maxRetries,
            Status = ScheduledNotificationStatus.Pending,
            Data = data ?? new Dictionary<string, object>(),
            RetryConfig = string.Empty,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

    public void MarkAsSent()
    {
        Status = ScheduledNotificationStatus.Sent;
        SentAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkAsFailed()
    {
        Status = ScheduledNotificationStatus.Failed;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Cancel()
    {
        if (Status != ScheduledNotificationStatus.Pending)
        {
            return;
        }

        Status = ScheduledNotificationStatus.Cancelled;
        CancelledAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public bool IsDue()
        => ScheduledAt <= DateTime.UtcNow && Status == ScheduledNotificationStatus.Pending;
}

/// <summary>
/// Trạng thái của thông báo lên lịch.
/// </summary>
public enum ScheduledNotificationStatus
{
    Pending = 0,
    Sent = 1,
    Cancelled = 2,
    Failed = 3
}
