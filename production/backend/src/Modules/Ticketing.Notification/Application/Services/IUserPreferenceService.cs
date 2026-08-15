using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Services;

/// <summary>
/// Service quản lý preference nhận thông báo của user.
/// </summary>
public interface IUserPreferenceService
{
    Task<UserNotificationPreference> GetPreferenceAsync(Guid userId, NotificationType type);
    Task UpdatePreferenceAsync(Guid userId, NotificationType type, bool? enableApp, bool? enableWeb, bool? enableEmail);
    Task<bool> IsChannelEnabledAsync(Guid userId, NotificationType type, NotificationChannel channel);
}
