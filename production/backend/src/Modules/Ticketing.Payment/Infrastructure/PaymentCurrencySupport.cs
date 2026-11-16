using Microsoft.Extensions.Hosting;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Payment.Contracts;

namespace Ticketing.Payment.Infrastructure;

/// <summary>Currency capability for the default payment provider and enabled extra routes.</summary>
public sealed class PaymentCurrencySupport(
    IPaymentProvider defaultProvider,
    VnpayAdapter? vnpayAdapter = null) : IEventPaymentCurrencySupport, IHostedService
{
    public bool SupportsCurrency(string currency)
    {
        var definition = CurrencyCatalog.Find(currency);
        return definition is not null
            && (defaultProvider.SupportsCurrency(definition.Code)
                || vnpayAdapter?.SupportsCurrency(definition.Code) == true);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!CurrencyCatalog.Supported.Any(currency => defaultProvider.SupportsCurrency(currency.Code)))
            throw new InvalidOperationException(
                $"Default payment provider '{defaultProvider.ProviderName}' supports none of the configured event currencies ({string.Join(", ", CurrencyCatalog.Supported.Select(currency => currency.Code))}). Configure a provider that supports at least one.");

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
