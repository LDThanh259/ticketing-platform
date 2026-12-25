using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Application;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Booking.Api;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Booking.Infrastructure.Workers;
using Ticketing.Core.Contracts;

namespace Ticketing.Booking;

/// <summary>
/// Composition root extension for the Booking module.
/// Module dependency: Booking -> Inventory (IInventoryReservationService), Catalog (ICatalogTicketTypeReader).
///
/// Layer structure:
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
/// </summary>
public static class BookingModuleExtensions
{
    public static IServiceCollection AddBookingModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddTicketIssuanceReaders(configuration);
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        if (hasPostgres)
        {
            services.AddSingleton(new PostgresBookingRateLimitStore(postgresConnection!));
            services.AddHostedService<BookingIdempotencyCleanupWorker>();
            services.AddHostedService<BookingRateLimitCleanupWorker>();
            services.AddHostedService<OrderExpiryWorker>();
        }

        // Application — command handlers
        services.AddScoped<BookingIdempotencyStore>();
        services.AddScoped<CreateHoldHandler>();
        services.AddScoped<CancelHoldHandler>();
        services.AddScoped<CreateOrderHandler>();
        services.AddScoped<FeePolicyService>();

        // Application — read-side của public Booking API
        services.AddScoped<BookingQueries>();
        services.AddScoped<PendingCheckoutQueries>();
        services.AddScoped<OrderTransferInstructionsQuery>();

        // Organizer Center: đơn hàng theo show (scope do caller giới hạn, không tự quyết
        // quyền). Chỉ đọc bảng của Booking.
        services.AddScoped<OrganizerOrderQueries>();

        // Cross-module contract (Booking → Ticketing): Ticketing đọc allocation ghế đã
        // chụp để ghi snapshot lên vé, không tự tra Inventory/Catalog.
        services.AddScoped<IBookingTicketDataReader, BookingTicketDataReader>();

        // Cross-module contract (Catalog → Booking): Catalog hỏi "show này đã có order
        // chưa" để quyết định có cho đổi Event.Currency hay không. Chiều phụ thuộc vẫn
        // là Booking → Catalog; interface đặt ở Core để hai module cùng tham chiếu.
        services.AddScoped<IEventTransactionProbe, BookingEventTransactionProbe>();

        // Cross-module contract (Catalog → Booking): Catalog hỏi điểm xu hướng theo
        // show từ vé đã bán để sắp xếp sort=trending. Chỉ đọc các bảng Booking sở hữu.
        services.AddScoped<IShowTrendingScoreReader, BookingShowTrendingScoreReader>();

        // Cross-module contract (Booking → Notification): dựng nội dung thông báo
        // booking từ dữ liệu order đã xác thực, không dựa vào payload client.
        services.AddScoped<IBookingOrderReader, BookingOrderReader>();

        // Payment mutates Booking-owned order/hold state through this contract while its
        // caller keeps the shared transaction.
        services.AddScoped<IBookingPaymentState, BookingPaymentState>();

        return services;
    }

    /// <summary>Registers Booking persistence and the two read contracts required to issue tickets.</summary>
    public static IServiceCollection AddTicketIssuanceReaders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var postgresConnection = configuration.GetConnectionString("Postgres");
        services.AddDbContext<BookingDbContext>(options =>
        {
            if (!string.IsNullOrWhiteSpace(postgresConnection))
                options.UseNpgsql(postgresConnection);
            else
                options.UseInMemoryDatabase("booking_inmemory");
        });

        services.AddScoped<IOrderSeatAllocationReader, OrderSeatAllocationReader>();
        services.AddScoped<IOrderTicketingReader, OrderTicketingReader>();
        return services;
    }
}
