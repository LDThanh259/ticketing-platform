using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<NotificationEntity>
{
    public void Configure(EntityTypeBuilder<NotificationEntity> builder)
    {
        builder.ToTable("Notifications");

        builder.HasKey(n => n.Id);

        builder.Property(n => n.UserId).IsRequired();
        builder.Property(n => n.TemplateId);
        // Nullable: thông báo hệ thống (identity...) không thuộc event nào.
        builder.Property(n => n.EventId);

        // NotificationContent lưu dạng JSONB (owned entity).
        builder.OwnsOne(n => n.Content, content =>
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

        builder.Property(n => n.ActionCode).HasMaxLength(100);
        var dictionaryComparer = new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<Dictionary<string, object>>(
            (c1, c2) => System.Text.Json.JsonSerializer.Serialize(c1, (System.Text.Json.JsonSerializerOptions?)null) ==
                        System.Text.Json.JsonSerializer.Serialize(c2, (System.Text.Json.JsonSerializerOptions?)null),
            c => System.Text.Json.JsonSerializer.Serialize(c, (System.Text.Json.JsonSerializerOptions?)null).GetHashCode(),
            c => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(
                     System.Text.Json.JsonSerializer.Serialize(c, (System.Text.Json.JsonSerializerOptions?)null),
                     (System.Text.Json.JsonSerializerOptions?)null) ?? new Dictionary<string, object>());

        builder.Property(n => n.Payload).HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<Dictionary<string, object>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, object>(),
            dictionaryComparer);
        builder.Property(n => n.Data).HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<Dictionary<string, object>>(v, (JsonSerializerOptions?)null) ?? new Dictionary<string, object>(),
            dictionaryComparer);

        builder.Property(n => n.Type).IsRequired().HasConversion<string>();
        builder.Property(n => n.Status).IsRequired().HasConversion<string>();
        builder.Property(n => n.Priority).IsRequired().HasConversion<string>();
        builder.Property(n => n.IsRead).IsRequired();
        builder.Property(n => n.CreatedAt).IsRequired();
        builder.Property(n => n.UpdatedAt);

        // Indexes phục vụ query của user và màn hình quản trị theo event.
        builder.HasIndex(n => n.UserId);
        builder.HasIndex(n => n.Status);
        builder.HasIndex(n => new { n.UserId, n.IsRead });
        builder.HasIndex(n => n.EventId);
        builder.HasIndex(n => n.CreatedAt);
        builder.HasIndex(n => n.ExpiredAt);

        builder.HasOne(n => n.Template)
            .WithMany()
            .HasForeignKey(n => n.TemplateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(n => n.Logs)
            .WithOne(l => l.NotificationEntity)
            .HasForeignKey(l => l.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(n => n.Attachments)
            .WithOne()
            .HasForeignKey(a => a.NotificationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
