using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;

/// <summary>
/// Composition root extension for the Payment module.
/// Module dependency: (no upstream dependencies)
///
/// Layer structure (to be populated as features are implemented):
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces and integration events for other modules
/// </summary>
public static class PaymentModuleExtensions
{
    public static IServiceCollection AddPaymentModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<VnpayOptions>(configuration.GetSection(VnpayOptions.SectionName));
        services.AddSingleton<VnpayAdapter>();
        services.AddDbContext<PaymentDbContext>(options =>
        {
            var connection = configuration.GetConnectionString("Postgres");
            if (string.IsNullOrWhiteSpace(connection))
                options.UseInMemoryDatabase("payment_inmemory");
            else
                options.UseNpgsql(connection);
        });
        services.AddHostedService<PaymentReconciliationWorker>();
        return services;
    }
}
