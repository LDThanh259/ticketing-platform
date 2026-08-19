using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Infrastructure.Persistence.Configurations;

public class NotificationUserConfiguration : IEntityTypeConfiguration<NotificationUser>
{
    public void Configure(EntityTypeBuilder<NotificationUser> builder)
    {
        builder.ToTable("NotificationUsers");

        builder.HasKey(u => u.Id);

        builder.Property(u => u.Email).HasMaxLength(255);
        builder.Property(u => u.PhoneNumber).HasMaxLength(30);
        builder.Property(u => u.Username).HasMaxLength(100);

        builder.HasIndex(u => u.Email);
        builder.HasIndex(u => u.PhoneNumber);
    }
}
