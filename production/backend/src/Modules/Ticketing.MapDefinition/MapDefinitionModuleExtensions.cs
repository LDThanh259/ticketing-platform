using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;

namespace Ticketing.MapDefinition;

/// <summary>
/// Composition root extension cho module MapDefinition.
/// Module dependency: (no upstream dependencies)
///
/// Layer structure (đang được triển khai dần):
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces và integration events cho module khác
/// </summary>
public static class MapDefinitionModuleExtensions
{
    public static IServiceCollection AddMapDefinitionModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Cross-module contract: Catalog đọc section capacity qua ISeatMapReader.
        // MVP: InMemory store seed từ config; thay bằng DB-backed khi có schema thật.
        services.AddSingleton<ISeatMapReader>(sp =>
            new InMemorySeatMapReader(configuration));

        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<MapDefinitionDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("mapdefinition_inmemory");
            }
        });

        // Reader dùng bởi Inventory consumer (ADR-010) — Scoped vì dùng DbContext
        services.AddScoped<IMapDefinitionReader, MapDefinitionReader>();

        return services;
    }
}