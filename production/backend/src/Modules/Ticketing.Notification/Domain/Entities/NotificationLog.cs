namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Lịch sử gửi thông báo theo từng kênh (dùng cho idempotency at-least-once:
/// unique index trên (NotificationId, Channel) khi trạng thái Success).
/// </summary>
public class NotificationLog
{
    public Guid Id { get; private set; }
    public Guid NotificationId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public NotificationLogStatus Status { get; private set; }
    public string? ErrorMessage { get; private set; }
    public string? RequestPayload { get; private set; }
    public string? ResponsePayload { get; private set; }
    public int RetryCount { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public NotificationEntity? NotificationEntity { get; private set; }

    private NotificationLog() { }

    public static NotificationLog Create(
        Guid notificationId,
        NotificationChannel channel,
        NotificationLogStatus status,
        string? errorMessage = null,
        object? requestPayload = null,
        object? responsePayload = null,
        int retryCount = 0)
        => new()
        {
            Id = Guid.NewGuid(),
            NotificationId = notificationId,
            Channel = channel,
            Status = status,
            ErrorMessage = errorMessage,
            RequestPayload = requestPayload is null
                ? null
                : System.Text.Json.JsonSerializer.Serialize(requestPayload),
            ResponsePayload = responsePayload is null
                ? null
                : System.Text.Json.JsonSerializer.Serialize(responsePayload),
            RetryCount = retryCount,
            CreatedAt = DateTime.UtcNow
        };
}

/// <summary>
/// Các kênh thông báo hỗ trợ.
/// </summary>
public enum NotificationChannel
{
    FcmApp = 0,
    FcmWeb = 1,
    InApp = 2,
    Email = 3,
    Sms = 4
}

/// <summary>
/// Trạng thái của log gửi thông báo.
/// </summary>
public enum NotificationLogStatus
{
    Success = 0,
    Failed = 1,
    Skipped = 2,
    InvalidToken = 3
}
