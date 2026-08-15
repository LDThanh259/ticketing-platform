namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// Dịch vụ gửi thông báo real-time qua SignalR.
/// </summary>
public interface ISignalRNotificationService
{
    /// <summary>
    /// Gửi thông báo tới user đang online.
    /// </summary>
    Task SendNotificationToUserAsync(Guid userId, object notification);

    /// <summary>
    /// Báo cho client biết thông báo đã được đọc (cập nhật UI real-time).
    /// </summary>
    Task NotifyNotificationReadAsync(Guid userId, Guid notificationId);
}
