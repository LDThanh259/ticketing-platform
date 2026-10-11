using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.PushNotification;

/// <summary>
/// Interface riêng cho FCM service (các tính năng đặc thù Firebase).
/// </summary>
public interface IFcmService : IPushNotificationService
{
    Task<FcmResult> SendToDeviceAsync(
        string token,
        string title,
        string body,
        Dictionary<string, string> data,
        NotificationPriority priority,
        int ttlHours);

    Task<FcmMulticastResult> SendMulticastAsync(
        List<string> tokens,
        string title,
        string body,
        Dictionary<string, string> data,
        NotificationPriority priority,
        int ttlHours,
        string? collapseKey = null);

    Task<bool> ValidateTokenAsync(string token);
}

public class FcmResult
{
    public bool Success { get; set; }
    public string? MessageId { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public bool IsRetryable { get; set; }
    public bool IsInvalidToken { get; set; }
}

public class FcmMulticastResult
{
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public List<FcmResult> Results { get; set; } = new();
    public List<string> SuccessfulTokens { get; set; } = new();
    public List<string> InvalidTokens { get; set; } = new();
}
