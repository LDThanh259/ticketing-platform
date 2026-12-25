using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Ticketing.Catalog.Infrastructure.Workers;
using Ticketing.Catalog.Options;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Application.Abstractions;

namespace Ticketing.Catalog;

/// <summary>
/// Composition root extension cho module Catalog.
/// Cross-module dependencies are expressed through Core contracts and Media.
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
        services.AddScoped<ShowMapService>();
        services.AddScoped<IPublicCatalogEventReader, PublicCatalogEventReader>();
        services.AddScoped<IMapDefinitionVenueScope, CatalogMapDefinitionVenueScope>();

        // Application — command handlers
        services.AddScoped<CreateEventCommandHandler>();
        services.AddScoped<ImportSourcesService>();
        services.AddScoped<Ticketing.Catalog.Application.Queries.ImportInventoryQuery>();
        services.AddScoped<Ticketing.Catalog.Application.Queries.ImportDashboardQuery>();
        services.AddScoped<UpdateEventCommandHandler>();
        services.AddScoped<SubmitEventCommandHandler>();
        services.AddScoped<IObjectDuplicator, EventObjectDuplicator>();
        services.AddScoped<ReviewEventCommandHandler>();
        services.AddScoped<CancelEventCommandHandler>();
        services.AddScoped<UpdateEventPayoutCommandHandler>();
        services.AddScoped<CreateShowCommandHandler>();
        services.AddScoped<CancelShowCommandHandler>();
        services.AddScoped<CreateTicketTypeCommandHandler>();
        services.AddScoped<CloseTicketTypeCommandHandler>();
        services.AddScoped<CreateVenueCommandHandler>();
        services.AddScoped<UpdateVenueCommandHandler>();
        services.AddScoped<UpdateTicketTypeCommandHandler>();
        services.AddScoped<SaveEventDraftCommandHandler>();
        services.AddScoped<SaveShowConfigurationCommandHandler>();
        services.AddScoped<UpdateShowScheduleCommandHandler>();
        services.AddScoped<DeleteShowCommandHandler>();
        services.AddScoped<DeleteTicketTypeCommandHandler>();

        // Application — queries
        services.AddScoped<PublicEventQueries>();
        services.AddScoped<OrganizerEventQueries>();
        services.AddScoped<VenueQueries>();
        services.AddScoped<EditorQueries>();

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

        // Nhân sự sự kiện: quyền cấp sự kiện cho mọi module và danh sách soát vé cho Admission.
        services.AddScoped<Ticketing.Core.Contracts.EventAccess.IEventAccessEvaluator, EventAccessEvaluator>();
        services.AddScoped<Ticketing.Core.Contracts.EventAccess.IEventStaffDirectory, EventStaffDirectory>();
        services.AddScoped<Ticketing.Catalog.Application.EventMembers.EventMembershipService>();
        services.AddScoped<Ticketing.Catalog.Application.EventScope>();
        services.AddScoped<Ticketing.Core.Contracts.EventAccess.IEventRouteResolver, Ticketing.Catalog.Application.CatalogEventRouteResolver>();

        // Notification dựng nội dung thông báo sự kiện và kiểm tra phạm vi event theo
        // tổ chức sở hữu; nó không được tham chiếu Catalog nên đi qua contract.
        services.AddScoped<ICatalogEventReader, CatalogEventReader>();
        // Booking → Catalog: tài khoản nhận chuyển khoản, chỉ trả cho chủ đơn đang chờ thanh toán.
        services.AddScoped<ICatalogEventPayeeReader, CatalogEventPayeeReader>();

        // Lifecycle events without a cross-module reaction get an ack so they are not
        // retried forever. Cancellation refund consumers are registered by Payment.
        foreach (var eventType in new[]
                 {
                     CatalogEventTypes.EventRejected,
                     CatalogEventTypes.TicketTypeClosed,
                 })
        {
            var eventTypeConstant = eventType;
            services.AddOutboxConsumer(eventType, sp => new CatalogLifecycleAcknowledgedConsumer(
                eventTypeConstant,
                sp.GetRequiredService<ILogger<CatalogLifecycleAcknowledgedConsumer>>()));
        }

        // Background worker: Show/TicketType status transitions
        services.AddHostedService<ShowStatusWorker>();

        // Nhân sự sự kiện: thu hồi khi rời BTC (outbox từ Identity) và đóng bản ghi quá hạn.
        services.AddOutboxConsumer<Ticketing.Catalog.Application.EventMembers.OrganizationMemberLeftConsumer>(
            Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.OrganizationMemberLeft);
        services.AddHostedService<Ticketing.Catalog.Infrastructure.Workers.EventMemberExpiryWorker>();

        return services;
    }
}
