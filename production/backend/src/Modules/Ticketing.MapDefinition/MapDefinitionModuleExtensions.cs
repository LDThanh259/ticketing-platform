using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application;
using Ticketing.Core.Contracts.MapDefinition;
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

        services.AddScoped<IMapVersionReader, DbMapVersionReader>();
        services.AddScoped<IMapSnapshotCreator, MapSnapshotCreator>();
        services.AddScoped<Ticketing.Media.Application.Abstractions.IMediaReferenceReader, MapImageReferenceReader>();

        // Map Editor / customer viewer application service
        services.AddScoped<VenueMapService>();
        services.AddScoped<ILegacyShowMapReader>(sp => sp.GetRequiredService<VenueMapService>());

        return services;
    }
}
