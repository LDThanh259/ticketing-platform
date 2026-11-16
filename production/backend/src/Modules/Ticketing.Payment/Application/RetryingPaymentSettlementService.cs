using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Payment.Application;

public sealed class RetryingPaymentSettlementService(
    IServiceScopeFactory scopeFactory,
    ILogger<RetryingPaymentSettlementService> logger) : IPaymentSettlementService
{
    public Task<PaymentSettlementResult> ApplyVerifiedPaymentSuccessAsync(
        VerifiedPaymentSuccess success, CancellationToken ct) =>
        PostgresTransactionRetry.ExecuteInFreshScopeAsync<PaymentSettlementService, PaymentSettlementResult>(
            scopeFactory, service => service.ApplyVerifiedPaymentSuccessAsync(success, ct),
            "payment.settle_success", logger, ct);

    public Task<PaymentSettlementResult> ApplyVerifiedPaymentFailureAsync(
        Guid manualReviewExceptionId, string providerReference, string source, CancellationToken ct) =>
        PostgresTransactionRetry.ExecuteInFreshScopeAsync<PaymentSettlementService, PaymentSettlementResult>(
            scopeFactory,
            service => service.ApplyVerifiedPaymentFailureAsync(manualReviewExceptionId, providerReference, source, ct),
            "payment.settle_failure", logger, ct);

    public Task<PaymentSettlementResult> ApplyVerifiedRefundAsync(
        Guid refundExceptionId, string providerRefundReference, long amountMinor, string currency,
        string source, CancellationToken ct) =>
        PostgresTransactionRetry.ExecuteInFreshScopeAsync<PaymentSettlementService, PaymentSettlementResult>(
            scopeFactory,
            service => service.ApplyVerifiedRefundAsync(
                refundExceptionId, providerRefundReference, amountMinor, currency, source, ct),
            "payment.settle_refund", logger, ct);
}
