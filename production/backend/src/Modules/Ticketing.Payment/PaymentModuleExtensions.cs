using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Ticketing.Payment.Contracts;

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
        services.Configure<PayPalOptions>(configuration.GetSection(PayPalOptions.SectionName));
        services.AddHttpClient("PayPal", (provider, client) =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayPalOptions>>().Value;
            if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri))
                throw new InvalidOperationException("PayPal:BaseUrl must be an absolute URL.");
            client.BaseAddress = baseUri;
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<PayPalAdapter>();
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<PayPalAdapter>());
        services.AddDbContext<PaymentDbContext>(options =>
        {
            var connection = configuration.GetConnectionString("Postgres");
            if (string.IsNullOrWhiteSpace(connection))
                throw new InvalidOperationException(
                    "ConnectionStrings:Postgres is required for the Payment module.");
            options.UseNpgsql(connection);
        });
        services.AddHostedService<PaymentReconciliationWorker>();
        return services;
    }
}
