using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Api.DTOs;

/// <summary>
/// Request tạo thông báo. UserId lấy từ claims (ICurrentUserContext), không nhận từ client.
/// </summary>
public class CreateNotificationRequest
{
    public required string TemplateCode { get; set; }
    public required Dictionary<string, object> Data { get; set; }
    public NotificationType Type { get; set; }
    public string? ActionCode { get; set; }
    public Dictionary<string, object>? Payload { get; set; }
    public List<NotificationAttachmentDto> Attachments { get; set; } = new();
    public NotificationPriority Priority { get; set; } = NotificationPriority.Normal;
}

/// <summary>
/// Request lên lịch gửi thông báo. UserId lấy từ claims.
/// </summary>
public class ScheduleNotificationRequest
{
    public required string TemplateCode { get; set; }
    public required Dictionary<string, object> Data { get; set; }
    public NotificationType Type { get; set; }
    public string? ActionCode { get; set; }
    public Dictionary<string, object>? Payload { get; set; }
    public List<NotificationAttachmentDto> Attachments { get; set; } = new();
    public DateTime ScheduledAt { get; set; }
}

public class NotificationResponse
{
    public Guid Id { get; set; }
    public required NotificationContentDto Content { get; set; }
    public NotificationType Type { get; set; }
    public NotificationStatus Status { get; set; }
    public NotificationPriority Priority { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public required Dictionary<string, object> Data { get; set; }
    public string? ActionCode { get; set; }
    public Dictionary<string, object>? Payload { get; set; }
    public List<NotificationAttachmentDto> Attachments { get; set; } = new();
}

public class RegisterDeviceTokenRequest
{
    public required string Token { get; set; }
    public DeviceType DeviceType { get; set; }
    public required string Platform { get; set; }
    public required string AppVersion { get; set; }
}

public class UpdatePreferenceRequest
{
    public NotificationType NotificationType { get; set; }
    public bool? EnableApp { get; set; }
    public bool? EnableWeb { get; set; }
    public bool? EnableEmail { get; set; }
}

public class NotificationPreferenceResponse
{
    public NotificationType NotificationType { get; set; }
    public bool EnableApp { get; set; }
    public bool EnableWeb { get; set; }
    public bool EnableEmail { get; set; }
}

public class NotificationStatsResponse
{
    public int TotalNotifications { get; set; }
    public int UnreadCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }
    public required Dictionary<string, int> ByType { get; set; }
    public required Dictionary<string, int> ByStatus { get; set; }
}

/// <summary>
/// Item dùng cho danh sách thông báo của user (query trực tiếp từ DB).
/// </summary>
public class NotificationQueryItem
{
    public Guid Id { get; set; }
    public string? Title { get; set; }
    public string? Content { get; set; }
    public string? ImageUrl { get; set; }
    public NotificationType Type { get; set; }
    public NotificationStatus Status { get; set; }
    public bool IsRead { get; set; }
    public string? ActionCode { get; set; }
    public DateTime CreatedAt { get; set; }
}
