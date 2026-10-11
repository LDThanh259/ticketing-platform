using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// Dịch vụ gửi Push Notification (FCM).
/// </summary>
public interface IPushNotificationService
{
    /// <summary>
    /// Gửi multicast tới nhiều device token; trả về danh sách token không hợp lệ.
    /// </summary>
    Task<PushNotificationResult> SendAsync(
        List<string> tokens,
        string title,
        string body,
        IDictionary<string, string>? data = null,
        NotificationPriority priority = NotificationPriority.Normal,
        int ttlHours = 72,
        string? collapseKey = null);

    /// <summary>
    /// Gửi tới một device token cụ thể.
    /// </summary>
    Task SendNotificationAsync(
        string token,
        string title,
        string body,
        string? imageUrl = null,
        string? actionCode = null,
        Dictionary<string, string>? payload = null);
}

/// <summary>
/// Kết quả gửi push (multicast - nhiều thiết bị).
/// </summary>
public class PushNotificationResult
{
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }
    public List<string> SuccessfulTokens { get; set; } = new();
    public List<string> InvalidTokens { get; set; } = new();
}
