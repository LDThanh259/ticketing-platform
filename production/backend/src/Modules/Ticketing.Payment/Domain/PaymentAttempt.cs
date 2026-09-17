namespace Ticketing.Payment.Domain;

public sealed class PaymentAttempt
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid ActorId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Provider { get; set; } = "VNPay";
    public string ProviderReference { get; set; } = "";
    public string? ProviderTransactionReference { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "VND";
    public PaymentStatus Status { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? RefundedAt { get; set; }

    // Reconciliation metadata (PAYMENT-005): durable scheduling/backoff lives on the row so a
    // crashed worker never loses the trail, and an exhausted item parks in the operator queue
    // instead of disappearing or being retried forever.
    public int ReconciliationAttempts { get; set; }
    public DateTime? NextReconciliationAt { get; set; }
    public DateTime? LastReconciledAt { get; set; }
    public bool RequiresManualReview { get; set; }

    /// <summary>Last discrepancy/error note (short safe text; never payload, signature or secret).</summary>
    public string? ReconciliationNote { get; set; }
}

public sealed class PaymentProviderEvent
{
    public Guid Id { get; set; }
    public string ProviderEventKey { get; set; } = "";
    public string ProviderReference { get; set; } = "";
    public string ResponseJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class PaymentException
{
    public Guid Id { get; set; }
    public Guid PaymentAttemptId { get; set; }
    public string Type { get; set; } = "";
    public string? IdempotencyKey { get; set; }
    public string? Reason { get; set; }
    public long AmountMinor { get; set; }
    public string ProviderReference { get; set; } = "";
    public string? ProviderRefundReference { get; set; }
    public PaymentExceptionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }

    public int ReconciliationAttempts { get; set; }
    public DateTime? NextReconciliationAt { get; set; }
    public DateTime? LastReconciledAt { get; set; }
    public bool RequiresManualReview { get; set; }
    public string? ReconciliationNote { get; set; }
}

/// <summary>Exception type constants shared by endpoints, refund flow and reconciliation worker.</summary>
public static class PaymentExceptionTypes
{
    /// <summary>Verified provider success arrived when the order was no longer payable; refund owed to buyer.</summary>
    public const string LateSuccessRefundPending = "LateSuccessRefundPending";

    /// <summary>Approved full refund whose provider outcome is not yet confirmed.</summary>
    public const string RefundPendingProviderConfirmation = "RefundPendingProviderConfirmation";

    /// <summary>
    /// Reconciliation đã hết retry hoặc phát hiện discrepancy (amount/reference/inventory):
    /// item giữ nguyên trạng thái và được đưa vào hàng chờ người xử lý qua admin queue.
    /// </summary>
    public const string PaymentRequiresManualReview = "PaymentRequiresManualReview";
}
