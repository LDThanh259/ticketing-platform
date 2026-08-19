namespace Ticketing.Booking;

/// <summary>
/// Composition root extension for the Booking module.
/// Module dependency: Booking -> Inventory, Payment, Identity
///
/// Layer structure (to be populated as features are implemented):
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces and integration events for other modules
/// </summary>
public static class BookingModuleExtensions
{
    public static IServiceCollection AddBookingModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Register module services here as features are implemented.
        return services;
    }
}
