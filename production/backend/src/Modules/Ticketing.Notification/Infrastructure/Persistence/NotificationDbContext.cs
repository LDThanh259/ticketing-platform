using Microsoft.EntityFrameworkCore;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Infrastructure.Persistence.Configurations;

namespace Ticketing.Notification.Infrastructure.Persistence;

/// <summary>
/// DbContext chính của module Notification.
/// </summary>
public class NotificationDbContext : DbContext, INotificationDbContext
{
    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options) { }

    public DbSet<NotificationEntity> Notifications => Set<NotificationEntity>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<NotificationTemplateVersion> NotificationTemplateVersions => Set<NotificationTemplateVersion>();
    public DbSet<UserDeviceToken> UserDeviceTokens => Set<UserDeviceToken>();
    public DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();
    public DbSet<ScheduledNotification> ScheduledNotifications => Set<ScheduledNotification>();
    public DbSet<NotificationAttachment> NotificationAttachments => Set<NotificationAttachment>();
    public DbSet<NotificationUser> NotificationUsers => Set<NotificationUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfiguration(new NotificationConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationLogConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationTemplateConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationTemplateVersionConfiguration());
        modelBuilder.ApplyConfiguration(new UserDeviceTokenConfiguration());
        modelBuilder.ApplyConfiguration(new UserNotificationPreferenceConfiguration());
        modelBuilder.ApplyConfiguration(new ScheduledNotificationConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationAttachmentConfiguration());
        modelBuilder.ApplyConfiguration(new NotificationUserConfiguration());
    }
}
