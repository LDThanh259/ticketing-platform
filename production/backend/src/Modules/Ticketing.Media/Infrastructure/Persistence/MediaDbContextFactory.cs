using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore;

namespace Ticketing.Media.Infrastructure.Persistence;

/// <summary>
/// Design-time factory cho dotnet-ef migrations CLI.
/// Đọc connection string từ environment variable MEDIA_DB,
/// fallback về localhost dev string.
/// </summary>
public sealed class MediaDbContextFactory : IDesignTimeDbContextFactory<MediaDbContext>
{
    public MediaDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("MEDIA_DB")
            ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new MediaDbContext(options);
    }
}