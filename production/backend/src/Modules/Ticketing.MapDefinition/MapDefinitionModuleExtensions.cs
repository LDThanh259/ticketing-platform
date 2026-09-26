using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;

namespace Ticketing.MapDefinition;

/// <summary>
/// Composition root extension cho module MapDefinition.
/// Module dependency: Media contract for validating and attaching venue images.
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

        // Cross-module contract: Catalog đọc section capacity qua ISeatMapReader.
        // F2 fix (bước 1): khi có Postgres dùng DbSeatMapReader — NGUỒN SỰ THẬT DUY NHẤT
        // là DB, trùng với nguồn Inventory provision (trước đây InMemory seed config tạo
        // 2 nguồn sự thật lệch nhau). InMemory chỉ còn cho dev/test thuần không DB.
        if (hasPostgres)
        {
            services.AddScoped<ISeatMapReader>(sp =>
                new DbSeatMapReader(sp.GetRequiredService<MapDefinitionDbContext>()));
        }
        else
        {
            services.AddSingleton<ISeatMapReader>(new InMemorySeatMapReader(configuration));
        }

        // Reader dùng bởi Inventory consumer (ADR-010) — Scoped vì dùng DbContext
        services.AddScoped<IMapDefinitionReader, MapDefinitionReader>();
        services.AddScoped<IMapVersionReader, DbMapVersionReader>();
        services.AddScoped<Ticketing.Media.Application.Abstractions.IMediaReferenceReader, MapImageReferenceReader>();

        // Map Editor / customer viewer application service
        services.AddScoped<VenueMapService>();

        return services;
    }
}
