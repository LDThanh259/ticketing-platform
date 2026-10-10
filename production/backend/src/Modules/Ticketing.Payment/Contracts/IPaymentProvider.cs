using Microsoft.AspNetCore.Http;

namespace Ticketing.Payment.Contracts;

public interface IPaymentProvider
{
    string ProviderName { get; }

    /// <summary>
    /// Provider có xử lý được <paramref name="currency"/> không.
    ///
    /// Endpoint PHẢI hỏi trước khi tạo attempt, không phải để sau khi bị provider từ
    /// chối: danh sách tiền tệ là thuộc tính của từng cổng, và lỗi "không hỗ trợ" là lỗi
    /// CẤU HÌNH tất định — retry sẽ không bao giờ thành công. PayPal trả
    /// `422 CURRENCY_NOT_SUPPORTED` cho VND (xem `PayPalAdapter.SupportedCurrencies`).
    /// </summary>
    bool SupportsCurrency(string currency);

    Task<PaymentProviderCheckoutResult> CreateCheckoutAsync(PaymentProviderCreateRequest request, CancellationToken ct);
    Task<PaymentProviderCaptureResult> CapturePaymentAsync(string providerReference, CancellationToken ct);
    Task<PaymentProviderWebhookResult?> VerifyWebhookAsync(PaymentProviderWebhookRequest request, CancellationToken ct);
    Task<PaymentProviderRefundResult> CreateRefundAsync(PaymentProviderRefundRequest request, CancellationToken ct);
    Task<PaymentProviderQueryResult> QueryPaymentAsync(string providerReference, CancellationToken ct);
    Task<PaymentProviderQueryResult> QueryRefundAsync(string providerRefundReference, CancellationToken ct);
}

public sealed record PaymentProviderCreateRequest(
    Guid AttemptId, Guid OrderId, string ProviderReference, long AmountMinor, string Currency,
    string ReturnUrl, string WebhookUrl, string? IdempotencyKey = null);

public sealed record PaymentProviderCheckoutResult(string RedirectUrl, string ProviderReference, string? RawProviderRequestMetadata);
public sealed record PaymentProviderCaptureResult(string? TransactionReference, PaymentProviderStatus Status, string RawPayloadSafeJson);

public sealed record PaymentProviderWebhookRequest(
    IReadOnlyDictionary<string, string> Headers, string RawBody);

public sealed record PaymentProviderWebhookResult(
    string ProviderEventKey, string ProviderReference, string? TransactionReference,
    PaymentProviderStatus Status, long? AmountMinor, string? Currency, string RawPayloadSafeJson,
    string EventType = "");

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
