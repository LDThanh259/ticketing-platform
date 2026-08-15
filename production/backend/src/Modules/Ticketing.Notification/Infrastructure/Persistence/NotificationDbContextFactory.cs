using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ticketing.Notification.Infrastructure.Persistence;

/// <summary>
/// Design-time factory cho dotnet-ef migrations CLI.
/// Đọc connection string từ environment variable NOTIFICATION_DB,
/// fallback về localhost dev string.
/// </summary>
public sealed class NotificationDbContextFactory : IDesignTimeDbContextFactory<NotificationDbContext>
{
    public NotificationDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("NOTIFICATION_DB")
            ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new NotificationDbContext(options);
    }
}
