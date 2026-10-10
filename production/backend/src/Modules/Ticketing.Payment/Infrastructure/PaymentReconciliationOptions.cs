namespace Ticketing.Payment.Infrastructure;

/// <summary>
/// Cấu hình reconciliation (PAYMENT-005). Batch/interval/retry/backoff đều cấu hình được;
/// giá trị mặc định là điểm khởi đầu, phải được đo lại ở staging trước go-live.
/// </summary>
public sealed class PaymentReconciliationOptions
{
    public const string SectionName = "Payment:Reconciliation";

    /// <summary>Tắt worker khi provider chưa sẵn sàng (route/worker vẫn rollback được bằng config).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Explicit kill switch for automatically moving money on late PayPal successes.</summary>
    public bool AutoRefundPayPalLateSuccess { get; set; }

    /// <summary>Submit provider refunds for paid orders affected by a cancelled event/show.</summary>
    public bool AutoRefundEventCancellation { get; set; } = true;

    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Số item tối đa mỗi vòng cho mỗi loại (attempt/refund); clamp 1..100.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Minimum delay between automatic refund submissions in one worker process.</summary>
    public int RefundMinIntervalMilliseconds { get; set; } = 250;

    /// <summary>Open the automatic refund circuit after this many consecutive submission failures.</summary>
    public int RefundCircuitBreakerFailureThreshold { get; set; } = 5;

    /// <summary>Pause new automatic refund submissions for this many seconds after the circuit opens.</summary>
    public int RefundCircuitBreakerOpenSeconds { get; set; } = 300;

    /// <summary>
    /// Age before querying an open Pending attempt; expired attempts are eligible immediately.
    /// </summary>
    public int PendingTimeoutSeconds { get; set; } = 300;

    /// <summary>Timeout mỗi lần gọi provider (query nằm NGOÀI transaction).</summary>
    public int ProviderTimeoutSeconds { get; set; } = 15;

    /// <summary>Sau số lần này item được giữ nguyên trạng thái + chuyển sang hàng chờ người xử lý.</summary>
    public int MaxAttempts { get; set; } = 5;

    public int BackoffBaseSeconds { get; set; } = 60;

    public int BackoffMaxSeconds { get; set; } = 3600;

    public int EffectiveBatchSize => Math.Clamp(BatchSize, 1, 100);

    public TimeSpan RefundMinInterval => TimeSpan.FromMilliseconds(Math.Clamp(RefundMinIntervalMilliseconds, 0, 60_000));

    public int EffectiveRefundCircuitBreakerFailureThreshold => Math.Max(RefundCircuitBreakerFailureThreshold, 1);

    public TimeSpan RefundCircuitBreakerOpenDuration =>
        TimeSpan.FromSeconds(Math.Clamp(RefundCircuitBreakerOpenSeconds, 1, 86_400));

    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Clamp(IntervalSeconds, 5, 3600));

    public TimeSpan ProviderTimeout => TimeSpan.FromSeconds(Math.Clamp(ProviderTimeoutSeconds, 1, 120));

    public TimeSpan ExpiryGrace => TimeSpan.FromSeconds(Math.Clamp(PendingTimeoutSeconds, 0, 86400));

    public int EffectiveMaxAttempts => Math.Max(MaxAttempts, 1);

    /// <summary>Exponential backoff có trần — retry hữu hạn rồi dừng ở manual review.</summary>
    public TimeSpan Backoff(int attempts)
    {
        var exponent = Math.Clamp(attempts - 1, 0, 20);
        var baseline = Math.Clamp(BackoffBaseSeconds, 1, 86400);
        var seconds = baseline * Math.Pow(2, exponent);
        var cap = Math.Clamp(BackoffMaxSeconds, baseline, 86400);
        return TimeSpan.FromSeconds(Math.Min(seconds, cap));
    }
}
