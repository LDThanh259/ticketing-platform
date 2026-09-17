using Microsoft.AspNetCore.Http;

namespace Ticketing.Payment.Contracts;

public interface IPaymentProvider
{
    string ProviderName { get; }
    Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(PaymentProviderCreateRequest request, CancellationToken ct);
    Task<PaymentProviderCaptureResult> CapturePaymentAsync(string providerReference, CancellationToken ct);
    Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(PaymentProviderWebhookRequest request, CancellationToken ct);
    Task<PaymentProviderRefundResult> CreateRefundAsync(PaymentProviderRefundRequest request, CancellationToken ct);
    Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct);
    Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct);
}

public sealed record PaymentProviderCreateRequest(
    Guid AttemptId, Guid OrderId, string ProviderReference, long AmountMinor, string Currency,
    string ReturnUrl, string WebhookUrl);

public sealed record PaymentProviderCheckoutResult(string RedirectUrl, string ProviderReference, string? RawProviderRequestMetadata);
public sealed record PaymentProviderCaptureResult(string? TransactionReference, PaymentProviderStatus Status, string RawPayloadSafeJson);

public sealed record PaymentProviderWebhookRequest(
    IReadOnlyDictionary<string, string> Headers, string RawBody);

public sealed record PaymentProviderWebhookResult(
    string ProviderEventKey, string ProviderReference, string? TransactionReference,
    PaymentProviderStatus Status, long AmountMinor, string Currency, string RawPayloadSafeJson);

public sealed record PaymentProviderRefundRequest(
    string ProviderCaptureReference, long AmountMinor, string Currency, string IdempotencyKey, string Reason);

public sealed record PaymentProviderRefundResult(
    string ProviderRefundReference, PaymentProviderStatus Status, string RawPayloadSafeJson,
    long? AmountMinor = null, string? Currency = null);

public sealed record PaymentProviderQueryResult(
    string ProviderReference, PaymentProviderStatus Status, string? TransactionReference,
    string? RefundReference, string RawPayloadSafeJson,
    long? AmountMinor = null, string? Currency = null);

public enum PaymentProviderStatus { Pending, Succeeded, Failed, Unknown }
