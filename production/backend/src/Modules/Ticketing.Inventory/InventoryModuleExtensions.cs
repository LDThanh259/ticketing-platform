using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Api;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory;

/// <summary>
/// Composition root extension for the Inventory module.
/// Module dependency: Ticketing.Core, Ticketing.Infrastructure, Ticketing.MapDefinition.
///
/// Layer structure:
///   Api/           - Controllers, request/response DTOs (Phase 5)
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Realtime/      - SSE payload contract, BackgroundService LISTEN (Phase 5)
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

        // Phase 5: realtime availability
        // Notifier: Scoped (dùng DbContext enlist). Nếu InMemory → NullNotifier (không Postgres → không NOTIFY).
        if (hasPostgres)
        {
            services.AddScoped<IAvailabilityNotifier, AvailabilityNotifier>();
        }
        else
        {
            services.AddScoped<IAvailabilityNotifier, NullAvailabilityNotifier>();
        }

        // Broadcaster: Singleton — tra cứu SSE subscribers trong memory
        services.AddSingleton<IAvailabilityBroadcaster, InMemoryAvailabilityBroadcaster>();
        // Listener: BackgroundService — LISTEN Postgres channel
        if (hasPostgres)
        {
            services.AddHostedService<InventoryNotifyListener>();
        }

        // Provisioning + consumer (ADR-010) — Scoped vì dùng DbContext + IInboxRepository
        services.AddScoped<IInventoryProvisioningService, InventoryProvisioningService>();
        services.AddScoped<IOutboxMessageConsumer, EventPublishedConsumer>();

        return services;
    }

    /// <summary>
    /// Mount SSE endpoint + snapshot REST. Gọi sau UseRouting() trong Program.cs.
    /// </summary>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
        => InventoryEndpoints.MapInventoryEndpoints(endpoints);
}