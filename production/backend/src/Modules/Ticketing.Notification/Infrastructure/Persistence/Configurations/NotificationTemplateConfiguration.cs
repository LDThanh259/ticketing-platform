using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class NotificationTemplateConfiguration : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.ToTable("NotificationTemplates");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Code).IsRequired().HasMaxLength(100);
        builder.Property(t => t.Name).IsRequired().HasMaxLength(200);
        builder.Property(t => t.Scope).IsRequired();
        builder.Property(t => t.EventId);
        builder.Property(t => t.CurrentVersion).IsRequired();
        builder.Property(t => t.IsActive).IsRequired();
        builder.Property(t => t.IsPushEnabled).IsRequired();
        builder.Property(t => t.IsEmailEnabled).IsRequired();
        builder.Property(t => t.IsSmsEnabled).IsRequired();
        builder.Property(t => t.CreatedAt).IsRequired();
        builder.Property(t => t.UpdatedAt);

        // Uniqueness theo phạm vi + notification key. Postgres coi NULL là khác nhau
        // trong UNIQUE thường, nên phải TÁCH HAI partial index thay vì một index chung:
        //   - System / EventDefault: key phải duy nhất trong phạm vi (EventId IS NULL).
        //   - EventSpecific: key phải duy nhất trong từng event.
        builder.HasIndex(t => new { t.Code, t.Scope })
            .IsUnique()
            .HasFilter("\"EventId\" IS NULL")
            .HasDatabaseName("IX_NotificationTemplates_Code_Scope_System");
        builder.HasIndex(t => new { t.Code, t.Scope, t.EventId })
            .IsUnique()
            .HasFilter("\"EventId\" IS NOT NULL")
            .HasDatabaseName("IX_NotificationTemplates_Code_Scope_Event");
        builder.HasIndex(t => t.IsActive);
        builder.HasIndex(t => new { t.Scope, t.EventId })
            .HasDatabaseName("IX_NotificationTemplates_Scope_EventId");

        builder.HasMany(t => t.Versions)
            .WithOne(v => v.Template)
            .HasForeignKey(v => v.TemplateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
