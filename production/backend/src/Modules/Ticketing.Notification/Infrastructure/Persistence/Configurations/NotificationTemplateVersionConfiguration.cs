using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class NotificationTemplateVersionConfiguration : IEntityTypeConfiguration<NotificationTemplateVersion>
{
    public void Configure(EntityTypeBuilder<NotificationTemplateVersion> builder)
    {
        builder.ToTable("NotificationTemplateVersions");

        builder.HasKey(v => v.Id);

        builder.Property(v => v.TemplateId).IsRequired();
        builder.Property(v => v.Version).IsRequired();

        builder.Property(v => v.PushTitle).HasMaxLength(500);
        builder.Property(v => v.PushContent).HasMaxLength(2000);
        builder.Property(v => v.PushImageUrl).HasMaxLength(1000);
        builder.Property(v => v.EmailSubject).HasMaxLength(500);
        builder.Property(v => v.EmailHtmlContent).HasColumnType("text");
        builder.Property(v => v.EmailInlineImageUrl).HasMaxLength(1000);
        builder.Property(v => v.SmsTextContent).HasMaxLength(500);

        var listComparer = new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<List<string>>(
            (c1, c2) => (c1 == null && c2 == null) || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
            c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
            c => c.ToList());

        builder.Property(v => v.Variables).HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>(),
            listComparer);

        builder.Property(v => v.Language).IsRequired().HasMaxLength(10);
        builder.Property(v => v.CreatedAt).IsRequired();

        builder.HasIndex(v => new { v.TemplateId, v.Version }).IsUnique();
    }
}
