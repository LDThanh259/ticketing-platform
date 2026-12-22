using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Application;
using Ticketing.Payment.Infrastructure;
using Ticketing.Core.Contracts;
using Microsoft.Extensions.Hosting;
using Ticketing.Payment.Persistence;
using Ticketing.Payment.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Infrastructure.Outbox;

/// <summary>
/// Composition root extension for the Payment module.
/// Booking dependency is limited to its owned payment state contract; Payment never resolves Booking persistence.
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
        if (configuration.GetValue<bool>("Payment:Vnpay:Enabled", false))
        {
            services.Configure<VnpayOptions>(configuration.GetSection(VnpayOptions.SectionName));
            services.AddSingleton<VnpayAdapter>();
        }
        services.Configure<PayPalOptions>(configuration.GetSection(PayPalOptions.SectionName));
        if (configuration.GetValue<bool>("Payment:LoadTestStub:Enabled"))
        {
            services.AddSingleton<IPaymentProvider, LoadTestPaymentProvider>();
        }
        else
        {
            services.AddHttpClient("PayPal", (provider, client) =>
            {
                var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PayPalOptions>>().Value;
                if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri)
                    || baseUri.Scheme != Uri.UriSchemeHttps
                    || !string.IsNullOrEmpty(baseUri.UserInfo)
                    || !string.IsNullOrEmpty(baseUri.Query)
                    || !string.IsNullOrEmpty(baseUri.Fragment)
                    || !(baseUri.Host.Equals("paypal.com", StringComparison.OrdinalIgnoreCase)
                        || baseUri.Host.EndsWith(".paypal.com", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("PayPal:BaseUrl must be an HTTPS PayPal API URL.");
                client.BaseAddress = baseUri;
                client.Timeout = TimeSpan.FromSeconds(15);
            });
            services.AddSingleton<PayPalAdapter>();
            services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<PayPalAdapter>());
        }

        services.AddSingleton<PaymentCurrencySupport>(sp => new PaymentCurrencySupport(
            sp.GetRequiredService<IPaymentProvider>(),
            configuration.GetValue<bool>("Payment:Vnpay:Enabled", false)
                ? sp.GetRequiredService<VnpayAdapter>()
                : null));
        services.AddSingleton<IEventPaymentCurrencySupport>(sp => sp.GetRequiredService<PaymentCurrencySupport>());
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<PaymentCurrencySupport>());
        services.Configure<PaymentReconciliationOptions>(
            configuration.GetSection(PaymentReconciliationOptions.SectionName));
        // Worker nhận trực tiếp instance đã bind từ config (một nguồn duy nhất: section cấu hình).
        services.AddSingleton(sp => sp
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<PaymentReconciliationOptions>>().Value);
        // Nguồn duy nhất của transition Paid/Refunded dùng chung cho webhook, admin refund và worker.
        services.AddScoped<PaymentSettlementService>();
        services.AddScoped<IPaymentSettlementService, RetryingPaymentSettlementService>();
        services.AddOutboxConsumer<PayPalWebhookOutboxConsumer>(PayPalWebhookOutboxConsumer.EventTypeName);
        // Organizer Center: số tiền đã hoàn thực sự theo tập order (chỉ đọc payment_attempts).
        services.AddScoped<OrganizerRefundQueries>();
        services.AddDbContext<PaymentDbContext>(options =>
        {
            var connection = configuration.GetConnectionString("Postgres");
            if (string.IsNullOrWhiteSpace(connection))
                options.UseInMemoryDatabase("payment_inmemory");
            else
                options.UseNpgsql(connection);
        });
        foreach (var eventType in new[] { CatalogEventTypes.EventCancelled, CatalogEventTypes.ShowCancelled })
        {
            var cancellationEventType = eventType;
            services.AddOutboxConsumer(eventType, sp => new PaymentCancellationRefundConsumer(
                cancellationEventType,
                sp.GetRequiredService<PaymentDbContext>(),
                sp.GetRequiredService<IBookingPaymentState>(),
                sp.GetRequiredService<Ticketing.Core.Contracts.ICatalogEventReader>(),
                sp.GetRequiredService<PaymentReconciliationOptions>(),
                sp.GetRequiredService<ILogger<PaymentCancellationRefundConsumer>>(),
                sp.GetRequiredService<IServiceScopeFactory>()));
        }
        services.AddHostedService<PaymentReconciliationWorker>();
        return services;
    }
}
