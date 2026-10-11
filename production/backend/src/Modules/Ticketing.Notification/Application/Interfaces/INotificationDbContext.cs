using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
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

    /// <summary>
    /// Truy cập khoá/transaction của provider. Cần cho các thao tác phải khoá ở tầng DB
    /// (đọc-sửa-ghi nhiều bước). Luôn kiểm tra <c>IsRelational()</c> trước khi gọi raw SQL:
    /// module chạy được cả trên InMemory ở dev/test, nơi các lệnh này không tồn tại.
    /// </summary>
    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
