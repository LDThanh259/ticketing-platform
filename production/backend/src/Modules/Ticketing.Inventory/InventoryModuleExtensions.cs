using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory;

/// <summary>
/// Composition root extension for the Inventory module.
/// Module dependency: Ticketing.Core, Ticketing.Infrastructure, Ticketing.MapDefinition.
///
/// Layer structure:
///   Api/           - Controllers, request/response DTOs (Phase 4-5)
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Realtime/      - SSE payload contract (Phase 5)
/// </summary>
public static class InventoryModuleExtensions
{
    public static IServiceCollection AddInventoryModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<InventoryDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("inventory_inmemory");
            }
        });

        services.AddScoped<IInventoryReservationService, InventoryReservationService>();
        services.AddScoped<IAvailabilityNotifier, NullAvailabilityNotifier>();

        // Provisioning + consumer (ADR-010) — Scoped vì dùng DbContext + IInboxRepository
        services.AddScoped<IInventoryProvisioningService, InventoryProvisioningService>();
        services.AddScoped<IOutboxMessageConsumer, EventPublishedConsumer>();

        return services;
    }
}