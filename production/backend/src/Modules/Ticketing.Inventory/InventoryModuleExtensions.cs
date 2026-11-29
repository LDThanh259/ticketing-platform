using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Api;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory;

/// <summary>
/// Composition root extension for the Inventory module.
/// Module dependencies: Ticketing.Core and Ticketing.Infrastructure.
///
/// Layer structure:
///   Api/           - Controllers, request/response DTOs, SignalR AvailabilityHub
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Realtime/      - Realtime availability contract: NOTIFY payload, listener,
///                    SignalR publisher (trước đây là SSE — đã refactor theo đề án
///                    "SSE → SignalR availability")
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
        services.AddScoped<OrganizerInventoryQueries>();
        services.AddScoped<IShowInventoryUsageProbe, ShowInventoryUsageProbe>();

        // D10a: Booking chụp metadata ghế qua contract này thay vì đọc InventoryDbContext.
        services.AddScoped<IInventoryItemMetadataReader, InventoryItemMetadataReader>();

        // ------------------------------------------------------------------
        // Realtime availability (Postgres NOTIFY → SignalR; SSE chỉ còn là
        // transport legacy được nuôi song song trong cửa sổ migration).
        // ------------------------------------------------------------------

        // Notifier: Scoped (dùng DbContext enlist). Nếu InMemory → NullNotifier (không Postgres → không NOTIFY).
        if (hasPostgres)
        {
            services.AddScoped<IAvailabilityNotifier, AvailabilityNotifier>();
        }
        else
        {
            services.AddScoped<IAvailabilityNotifier, NullAvailabilityNotifier>();
        }

        // Broadcaster legacy: singleton — chỉ còn phục vụ SSE endpoint trong thời gian
        // migration (fanout bên dưới). Bỏ registration này khi xóa SSE ở release cleanup.
        services.AddSingleton<IAvailabilityBroadcaster, InMemoryAvailabilityBroadcaster>();

        // Publisher SignalR: singleton — IHubContext thread-safe, không giữ state theo connection.
        services.AddSingleton<SignalRAvailabilityPublisher>();

        // IAvailabilityRealtimePublisher mặc định là fanout SignalR + legacy SSE.
        // Factory chạy lazy nên thiếu AddSignalR (test thuần DI) không lỗi lúc register.
        services.AddSingleton<IAvailabilityRealtimePublisher>(sp => new FanoutAvailabilityRealtimePublisher(
            sp.GetRequiredService<SignalRAvailabilityPublisher>(),
            sp.GetService<IAvailabilityBroadcaster>()));

        // Listener: BackgroundService — LISTEN Postgres channel, gọi publisher sau NOTIFY
        // (tức luôn sau commit — NOTIFY không deliver trước commit). Chạy khi có Postgres.
        // HoldExpiryWorker (F1 fix): quét hold hết hạn theo batch — trước đây method
        // ReleaseExpiredBatchAsync không có caller nào nên hold expired không được reclaim.
        // GaHoldExpiryWorker (F1-GA fix): sweep riêng cho GA (config key tách biệt vì
        // volume GA khác seat) — hoàn trả HeldQuantity qua inventory_bucket_holds.
        if (hasPostgres)
        {
            services.AddHostedService<InventoryNotifyListener>();
            services.AddHostedService<HoldExpiryWorker>();
            services.AddHostedService<GaHoldExpiryWorker>();
        }

        // Provisioning + consumer (ADR-010) — Scoped vì dùng DbContext + IInboxRepository
        services.AddScoped<IInventoryProvisioningService, InventoryProvisioningService>();
        services.AddOutboxConsumer<EventPublishedConsumer>("catalog.event.published");

        return services;
    }

    /// <summary>
    /// Mount snapshot REST + SSE endpoint (legacy, migration window). Gọi sau UseRouting().
    /// AvailabilityHub (/hubs/availability) được map riêng trong Ticketing.Api/Program.cs
    /// cạnh /hubs/notifications — dùng chung SignalR infrastructure của composition root.
    /// </summary>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
        => InventoryEndpoints.MapInventoryEndpoints(endpoints);
}
