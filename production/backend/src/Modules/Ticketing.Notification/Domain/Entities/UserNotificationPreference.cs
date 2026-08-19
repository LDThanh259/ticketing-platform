namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Cấu hình nhận thông báo của người dùng theo từng loại Notification.
/// </summary>
public class UserNotificationPreference
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public NotificationType NotificationType { get; private set; }
    public bool EnableApp { get; private set; }
    public bool EnableWeb { get; private set; }
    public bool EnableEmail { get; private set; }
    public Dictionary<string, object> CustomSettings { get; private set; } = new();
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    private UserNotificationPreference() { }

    /// <summary>
    /// Tạo cấu hình mặc định (bật tất cả).
    /// </summary>
    public static UserNotificationPreference Create(Guid userId, NotificationType notificationType)
    {
        var now = DateTime.UtcNow;
        return new UserNotificationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            NotificationType = notificationType,
            EnableApp = true,
            EnableWeb = true,
            EnableEmail = true,
            CustomSettings = new Dictionary<string, object>(),
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void UpdatePreference(bool? enableApp = null, bool? enableWeb = null, bool? enableEmail = null)
    {
        if (enableApp.HasValue)
        {
            EnableApp = enableApp.Value;
        }

        if (enableWeb.HasValue)
        {
            EnableWeb = enableWeb.Value;
        }

        if (enableEmail.HasValue)
        {
            EnableEmail = enableEmail.Value;
        }

        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Kiểm tra người dùng có cho phép gửi qua kênh này không.
    /// </summary>
    public bool IsChannelEnabled(NotificationChannel channel)
        => channel switch
        {
            NotificationChannel.FcmApp => EnableApp,
            NotificationChannel.FcmWeb => EnableWeb,
            NotificationChannel.Email => EnableEmail,
            NotificationChannel.Sms => true,
            NotificationChannel.InApp => true,
            _ => false
        };
}
