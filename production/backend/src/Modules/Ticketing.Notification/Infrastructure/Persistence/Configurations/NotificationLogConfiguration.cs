using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class NotificationLogConfiguration : IEntityTypeConfiguration<NotificationLog>
{
    public void Configure(EntityTypeBuilder<NotificationLog> builder)
    {
        builder.ToTable("NotificationLogs");

        builder.HasKey(l => l.Id);

        builder.Property(l => l.NotificationId).IsRequired();
        builder.Property(l => l.Channel).IsRequired().HasConversion<string>();
        builder.Property(l => l.Status).IsRequired().HasConversion<string>();
        builder.Property(l => l.ErrorMessage).HasMaxLength(2000);
        builder.Property(l => l.RequestPayload).HasColumnType("jsonb");
        builder.Property(l => l.ResponsePayload).HasColumnType("jsonb");
        builder.Property(l => l.RetryCount).IsRequired();
        builder.Property(l => l.CreatedAt).IsRequired();

        builder.HasIndex(l => l.NotificationId);
        builder.HasIndex(l => l.Status);
        builder.HasIndex(l => l.CreatedAt);

        // Idempotency at-least-once: mỗi (NotificationId, Channel) chỉ được gửi thành công 1 lần.
        builder.HasIndex(l => new { l.NotificationId, l.Channel })
            .IsUnique()
            .HasFilter("\"Status\" = 'Success'");
    }
}
