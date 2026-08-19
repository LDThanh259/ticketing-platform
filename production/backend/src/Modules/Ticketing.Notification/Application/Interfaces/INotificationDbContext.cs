using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application.Interfaces;

/// <summary>
/// DbContext của module Notification (chỉ expose các DbSet cần thiết).
/// </summary>
public interface INotificationDbContext
{
    DbSet<NotificationEntity> Notifications { get; }
    DbSet<NotificationLog> NotificationLogs { get; }
    DbSet<NotificationTemplate> NotificationTemplates { get; }
    DbSet<NotificationTemplateVersion> NotificationTemplateVersions { get; }
    DbSet<UserDeviceToken> UserDeviceTokens { get; }
    DbSet<UserNotificationPreference> UserNotificationPreferences { get; }
    DbSet<ScheduledNotification> ScheduledNotifications { get; }
    DbSet<NotificationAttachment> NotificationAttachments { get; }
    DbSet<NotificationUser> NotificationUsers { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
