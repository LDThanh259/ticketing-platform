using Ticketing.Core.Money;
using Ticketing.Payment.Contracts;

namespace Ticketing.Payment.Infrastructure;

/// <summary>Disposable provider for isolated load tests; every money-moving operation stays pending.</summary>
public sealed class LoadTestPaymentProvider : IPaymentProvider
{
    public string ProviderName => "PayPal";

    public bool SupportsCurrency(string currency) =>
        CurrencyCatalog.Find(currency)?.MinorUnitDigits == 2;

    public Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(
        PaymentProviderCreateRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var reference = $"LOADTEST-{request.AttemptId:N}";
        return Task.FromResult(new PaymentProviderCheckoutResult(
            $"https://example.invalid/load-test/{reference}", reference, "{}"));
    }

    public Task<PaymentProviderCaptureResult> CapturePaymentAsync(string providerReference, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new PaymentProviderCaptureResult(null, PaymentProviderStatus.Pending, "{}"));
    }

    public Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(PaymentProviderWebhookRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<PaymentProviderWebhookResult?>(null);
    }

    public Task<PaymentProviderRefundResult> CreateRefundAsync(PaymentProviderRefundRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new PaymentProviderRefundResult(
            $"LOADTEST-REFUND-{Guid.NewGuid():N}", PaymentProviderStatus.Pending, "{}",
            request.AmountMinor, request.Currency));
    }

    public Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new PaymentProviderQueryResult(
            providerReference, PaymentProviderStatus.Pending, null, null, "{}"));
    }

    public Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new PaymentProviderQueryResult(
            providerRefundReference, PaymentProviderStatus.Pending, null, providerRefundReference, "{}"));
    }
}
