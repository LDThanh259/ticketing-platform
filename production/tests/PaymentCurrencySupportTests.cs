using Ticketing.Payment.Contracts;
using Ticketing.Payment.Infrastructure;
using Xunit;

public sealed class PaymentCurrencySupportTests
{
    [Fact]
    public async Task Startup_fails_when_default_provider_supports_no_configured_currency()
    {
        var support = new PaymentCurrencySupport(new StubProvider());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => support.StartAsync(default));

        Assert.Contains("StubProvider", error.Message);
        Assert.Contains("USD", error.Message);
        Assert.Contains("none of the configured event currencies", error.Message);
    }

    [Fact]
    public void Currency_support_uses_only_the_default_and_enabled_routes()
    {
        var provider = new StubProvider("USD");
        var paypalOnly = new PaymentCurrencySupport(provider);
        var withVnpay = new PaymentCurrencySupport(provider, new VnpayAdapter(
            Microsoft.Extensions.Options.Options.Create(new VnpayOptions())));

        Assert.True(paypalOnly.SupportsCurrency("USD"));
        Assert.False(paypalOnly.SupportsCurrency("VND"));
        Assert.True(withVnpay.SupportsCurrency("VND"));
        Assert.False(paypalOnly.SupportsCurrency("JPY"));
    }

    private sealed class StubProvider(params string[] supportedCurrencies) : IPaymentProvider
    {
        private readonly HashSet<string> _supported = supportedCurrencies.ToHashSet(StringComparer.OrdinalIgnoreCase);
        public string ProviderName => nameof(StubProvider);
        public bool SupportsCurrency(string currency) => _supported.Contains(currency);
        public Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(PaymentProviderCreateRequest request, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<PaymentProviderCaptureResult> CapturePaymentAsync(string providerReference, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(PaymentProviderWebhookRequest request, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<PaymentProviderRefundResult> CreateRefundAsync(PaymentProviderRefundRequest request, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
