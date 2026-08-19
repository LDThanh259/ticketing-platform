namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Value object chứa nội dung thông báo theo từng kênh.
/// Được lưu dạng JSON (owned entity) trong Notification/ScheduledNotification.
/// </summary>
public class NotificationContent
{
    public string? PushTitle { get; set; }
    public string? PushContent { get; set; }
    public string? PushImageUrl { get; set; }

    public string? EmailSubject { get; set; }
    public string? EmailBody { get; set; }
    public string? EmailImageUrl { get; set; }

    public string? SmsContent { get; set; }

    public static NotificationContent CreateForPush(string title, string content, string? imageUrl = null)
        => new() { PushTitle = title, PushContent = content, PushImageUrl = imageUrl };

    public static NotificationContent CreateForEmail(string subject, string body, string? imageUrl = null)
        => new() { EmailSubject = subject, EmailBody = body, EmailImageUrl = imageUrl };

    public static NotificationContent CreateForSms(string content)
        => new() { SmsContent = content };

    public static NotificationContent CreateForAllChannels(
        string? pushTitle = null,
        string? pushContent = null,
        string? pushImageUrl = null,
        string? emailSubject = null,
        string? emailBody = null,
        string? emailImageUrl = null,
        string? smsContent = null)
        => new()
        {
            PushTitle = pushTitle,
            PushContent = pushContent,
            PushImageUrl = pushImageUrl,
            EmailSubject = emailSubject,
            EmailBody = emailBody,
            EmailImageUrl = emailImageUrl,
            SmsContent = smsContent
        };

    public bool HasPushContent() => !string.IsNullOrEmpty(PushTitle) || !string.IsNullOrEmpty(PushContent);
    public bool HasEmailContent() => !string.IsNullOrEmpty(EmailSubject) || !string.IsNullOrEmpty(EmailBody);
    public bool HasSmsContent() => !string.IsNullOrEmpty(SmsContent);
}
