using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class ScheduledNotificationConfiguration : IEntityTypeConfiguration<ScheduledNotification>
{
    public void Configure(EntityTypeBuilder<ScheduledNotification> builder)
    {
        builder.ToTable("ScheduledNotifications");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.UserId).IsRequired();
        builder.Property(s => s.TemplateId).IsRequired();

        builder.OwnsOne(s => s.Content, content =>
        {
            content.ToJson();
            content.Property(c => c.PushTitle).HasMaxLength(500);
            content.Property(c => c.PushContent).HasMaxLength(2000);
            content.Property(c => c.PushImageUrl).HasMaxLength(1000);
            content.Property(c => c.EmailSubject).HasMaxLength(500);
            content.Property(c => c.EmailBody).HasMaxLength(10000);
            content.Property(c => c.EmailImageUrl).HasMaxLength(1000);
            content.Property(c => c.SmsContent).HasMaxLength(500);
        });

        builder.Property(s => s.Data).HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<Dictionary<string, object>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, object>());

        builder.Property(s => s.Type).IsRequired().HasConversion<string>();
        builder.Property(s => s.ScheduledAt).IsRequired();
        builder.Property(s => s.Timezone).HasMaxLength(50).HasDefaultValue("UTC");
        builder.Property(s => s.MaxRetries).HasDefaultValue(3);
        builder.Property(s => s.RetryConfig).HasColumnType("text");
        builder.Property(s => s.Status).IsRequired().HasConversion<string>();
        builder.Property(s => s.CreatedAt).IsRequired();
        builder.Property(s => s.UpdatedAt);

        builder.HasIndex(s => s.UserId);
        builder.HasIndex(s => new { s.ScheduledAt, s.Status });
        builder.HasIndex(s => s.Status);
    }
}
