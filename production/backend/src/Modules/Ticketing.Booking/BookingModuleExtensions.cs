using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Infrastructure.Persistence;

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
        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<BookingDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("booking_inmemory");
            }
        });

        // Application — command handlers
        services.AddScoped<BookingIdempotencyStore>();
        services.AddScoped<CreateHoldHandler>();
        services.AddScoped<CancelHoldHandler>();
        services.AddScoped<CreateOrderHandler>();

        // Application — read-side của public Booking API
        services.AddScoped<BookingQueries>();

        return services;
    }
}
