using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Ticketing.Catalog.Infrastructure.Workers;
using Ticketing.Catalog.Options;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Application.Abstractions;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Catalog;

/// <summary>
/// Composition root extension cho module Catalog.
/// Module dependency: Catalog → MapDefinition (IMapVersionReader), Catalog → Media (IMediaReader).
///
/// Layer structure:
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces và integration events cho module khác
/// </summary>
public static class CatalogModuleExtensions
{
    public static IServiceCollection AddCatalogModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Options
        services.Configure<CatalogOptions>(configuration.GetSection(CatalogOptions.SectionName));
        services.AddSingleton(sp =>
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CatalogOptions>>().Value);

        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<CatalogDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("catalog_inmemory");
            }
        });

        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<IPublicCatalogEventReader, PublicCatalogEventReader>();
        services.AddScoped<IMapDefinitionVenueScope, CatalogMapDefinitionVenueScope>();

        // Application — command handlers
        services.AddScoped<CreateEventCommandHandler>();
        services.AddScoped<UpdateEventCommandHandler>();
        services.AddScoped<SubmitEventCommandHandler>();
        services.AddScoped<ReviewEventCommandHandler>();
        services.AddScoped<CancelEventCommandHandler>();
        services.AddScoped<CreateShowCommandHandler>();
        services.AddScoped<CancelShowCommandHandler>();
        services.AddScoped<CreateTicketTypeCommandHandler>();
        services.AddScoped<CloseTicketTypeCommandHandler>();
        services.AddScoped<CreateVenueCommandHandler>();
        services.AddScoped<UpdateVenueCommandHandler>();
        services.AddScoped<UpdateTicketTypeCommandHandler>();
        services.AddScoped<AssignMapVersionCommandHandler>();

        // Application — queries
        services.AddScoped<PublicEventQueries>();
        services.AddScoped<OrganizerEventQueries>();
        services.AddScoped<VenueQueries>();

        // Cross-module contracts (Booking → Catalog)
        services.AddScoped<ICatalogTicketTypeReader, CatalogTicketTypeReader>();

        // D10a: Booking chụp map version của show khi tạo order, không đọc DbContext Catalog.
        services.AddScoped<ICatalogShowMapReader, CatalogShowMapReader>();

        // TICKETING-002: Ticketing đọc lịch show để tính hạn token vé (hết show + 24h, D5).
        services.AddScoped<ICatalogShowScheduleReader, CatalogShowScheduleReader>();

        // Cross-module contracts (Inventory AvailabilityHub → Catalog): validate show
        // trước khi cho connection SignalR vào group availability:show:{showId}
        services.AddScoped<IShowAccessibilityChecker, CatalogShowAccessibilityChecker>();

        // Admission cấp phân công quét vé nên phải biết show thuộc tổ chức nào; nó không
        // được tham chiếu Catalog nên đi qua contract (xem IShowOrganizationResolver).
        services.AddScoped<IShowOrganizationResolver, CatalogShowOrganizationResolver>();

        // Notification dựng nội dung thông báo sự kiện và kiểm tra phạm vi event theo
        // tổ chức sở hữu; nó không được tham chiếu Catalog nên đi qua contract.
        services.AddScoped<ICatalogEventReader, CatalogEventReader>();

        // Lifecycle events without a cross-module reaction today get an ack so a
        // normal cancel/reject/close is not retried and quarantined by the outbox worker.
        foreach (var eventType in new[]
                 {
                     CatalogEventTypes.EventCancelled,
                     CatalogEventTypes.ShowCancelled,
                     CatalogEventTypes.EventRejected,
                     CatalogEventTypes.TicketTypeClosed,
                 })
        {
            var eventTypeConstant = eventType;
            services.AddScoped<IOutboxMessageConsumer>(sp => new CatalogLifecycleAcknowledgedConsumer(
                eventTypeConstant,
                sp.GetRequiredService<ILogger<CatalogLifecycleAcknowledgedConsumer>>()));
        }

        // Background worker: Show/TicketType status transitions
        services.AddHostedService<ShowStatusWorker>();

        return services;
    }
}
