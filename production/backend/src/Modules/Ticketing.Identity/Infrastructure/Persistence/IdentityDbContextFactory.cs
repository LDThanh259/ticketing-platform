using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Ticketing.Identity.Infrastructure.Persistence;

/// <summary>
/// Design-time factory cho dotnet-ef migrations CLI.
/// Đọc connection string từ environment variable IDENTITY_DB
/// hoặc fallback về localhost dev string.
/// </summary>
public sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("IDENTITY_DB")
            ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new IdentityDbContext(options);
    }
}
