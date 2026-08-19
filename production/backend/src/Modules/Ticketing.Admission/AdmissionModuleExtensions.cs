namespace Ticketing.Admission;

/// <summary>
/// Composition root extension for the Admission module.
/// Module dependency: Admission -> Ticketing, Identity
///
/// Layer structure (to be populated as features are implemented):
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces and integration events for other modules
/// </summary>
public static class AdmissionModuleExtensions
{
    public static IServiceCollection AddAdmissionModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Register module services here as features are implemented.
        return services;
    }
}
