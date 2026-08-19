namespace Ticketing.Notification.Domain.Entities;

/// <summary>
/// Device token (FCM) của người dùng để gửi push notification.
/// </summary>
public class UserDeviceToken
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Token { get; private set; } = string.Empty;
    public DeviceType DeviceType { get; private set; }
    public string Platform { get; private set; } = string.Empty;
    public string AppVersion { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public DateTime LastUsedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    private UserDeviceToken() { }

    public static UserDeviceToken Create(
        Guid userId,
        string token,
        DeviceType deviceType,
        string platform,
        string appVersion)
    {
        var now = DateTime.UtcNow;
        return new UserDeviceToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Token = token,
            DeviceType = deviceType,
            Platform = platform,
            AppVersion = appVersion,
            IsActive = true,
            LastUsedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void UpdateLastUsed()
    {
        LastUsedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Deactivate()
    {
        IsActive = false;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Reactivate()
    {
        IsActive = true;
        UpdatedAt = DateTime.UtcNow;
    }
}

/// <summary>
/// Loại thiết bị.
/// </summary>
public enum DeviceType
{
    Mobile = 0,
    Web = 1
}
