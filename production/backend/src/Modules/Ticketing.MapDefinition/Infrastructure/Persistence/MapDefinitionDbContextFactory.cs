using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ticketing.MapDefinition.Infrastructure.Persistence;

/// <summary>
/// Design-time factory cho dotnet-ef migrations CLI.
/// Đọc connection string từ environment variable MAPDEFINITION_DB,
/// fallback về localhost dev string (giống CatalogDbContextFactory).
/// </summary>
public sealed class MapDefinitionDbContextFactory : IDesignTimeDbContextFactory<MapDefinitionDbContext>
{
    public MapDefinitionDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("MAPDEFINITION_DB")
            ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new MapDefinitionDbContext(options);
    }
}
