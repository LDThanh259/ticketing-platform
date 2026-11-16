namespace Ticketing.Payment.Domain;

public enum PaymentRefundReason { OrganizerCancelled, SystemError, BuyerRequested }

public sealed class PaymentAttempt
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public Guid ActorId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Provider { get; set; } = "VNPay";
    public string ProviderReference { get; set; } = "";
    /// <summary>Stable PayPal checkout POST idempotency key persisted before the network call.</summary>
    public string? ProviderRequestId { get; set; }
    public string? ProviderTransactionReference { get; set; }

    /// <summary>
    /// Approval URL (PayPal `approve` link) trả về đúng một lần lúc tạo checkout, lưu lại để
    /// buyer CÓ THỂ TIẾP TỤC đúng approval đó khi request được retry hoặc khi quay lại
    /// checkout với key mới.
    ///
    /// KHÔNG dựng lại được: PayPal chỉ trả `links[rel=approve]` trong response tạo order, và
    /// `GET /v2/checkout/orders/{id}` không bảo đảm trả lại link đó cho mọi trạng thái —
    /// không có cơ sở để coi đó là "tái dựng an toàn và ổn định". Vì vậy URL được lưu bền
    /// vững, và chỉ ghi khi provider thật sự trả về.
    ///
    /// Đây là bí mật của buyer: chỉ chủ attempt được đọc lại qua endpoint đã owner-scoped,
    /// KHÔNG bao giờ ghi log hay trả cho actor khác.
    /// </summary>
    public string? ProviderApprovalUrl { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "VND";
    public PaymentStatus Status { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? RefundedAt { get; set; }
    public PaymentRefundReason? RefundReason { get; set; }

    // Reconciliation metadata (PAYMENT-005): durable scheduling/backoff lives on the row so a
    // crashed worker never loses the trail, and an exhausted item parks in the operator queue
    // instead of disappearing or being retried forever.
    public int ReconciliationAttempts { get; set; }
    public DateTime? NextReconciliationAt { get; set; }
    public DateTime? LastReconciledAt { get; set; }
    public bool RequiresManualReview { get; set; }

    /// <summary>Last discrepancy/error note (short safe text; never payload, signature or secret).</summary>
    public string? ReconciliationNote { get; set; }
    public ICollection<ProviderFeeRecord> ProviderFeeRecords { get; set; } = new List<ProviderFeeRecord>();
}

public sealed class PaymentProviderEvent
{
    public Guid Id { get; set; }
    public string ProviderEventKey { get; set; } = "";
    public string ProviderReference { get; set; } = "";
    public string? EventType { get; set; }
    public Guid? PaymentAttemptId { get; set; }
    public string ResponseJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class PaymentException
{
    public Guid Id { get; set; }
    public Guid PaymentAttemptId { get; set; }
    public string Type { get; set; } = "";
    public string? IdempotencyKey { get; set; }
    public string? ProviderRequestId { get; set; }
    public string? Reason { get; set; }
    public PaymentRefundReason? RefundReason { get; set; }
    public long AmountMinor { get; set; }
    public long? ActualAmountMinor { get; set; }
    public string? ActualCurrency { get; set; }
    public string? Provider { get; set; }
    public string ProviderReference { get; set; } = "";
    public string? ProviderEventKey { get; set; }
    public string? CreatedBy { get; set; }
    public string? ProviderRefundReference { get; set; }
    public PaymentExceptionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }

    public int ReconciliationAttempts { get; set; }
    public DateTime? NextReconciliationAt { get; set; }
    public DateTime? LastReconciledAt { get; set; }
    public bool RequiresManualReview { get; set; }
    public string? ReconciliationNote { get; set; }

    /// <summary>Operator acknowledged this pending review item, suppressing repeat backlog alerts.</summary>
    public DateTime? ManualReviewAcknowledgedAt { get; set; }
    public string? ManualReviewAcknowledgedBy { get; set; }
}

/// <summary>Exception type constants shared by endpoints, refund flow and reconciliation worker.</summary>
public static class PaymentExceptionTypes
{
    /// <summary>Verified success reported money that differs from the payment attempt.</summary>
    public const string AmountMismatch = "AmountMismatch";

    /// <summary>Verified provider success arrived when the order was no longer payable; refund owed to buyer.</summary>
    public const string LateSuccessRefundPending = "LateSuccessRefundPending";

    /// <summary>Approved full refund whose provider outcome is not yet confirmed.</summary>
    public const string RefundPendingProviderConfirmation = "RefundPendingProviderConfirmation";

    /// <summary>Marks the full PayPal refund created automatically for a verified late success.</summary>
    public const string AutomaticLateSuccessRefund = "automatic_late_success_refund";

    /// <summary>Reason prefix that asks reconciliation to refund a cancelled event/show.</summary>
    public const string EventCancellationRefundReasonPrefix = "event_cancelled:";

    public const string ShowCancellationRefundReasonPrefix = "show_cancelled:";

    /// <summary>
    /// Reconciliation đã hết retry hoặc phát hiện discrepancy (amount/reference/inventory):
    /// item giữ nguyên trạng thái và được đưa vào hàng chờ người xử lý qua admin queue.
    /// </summary>
    public const string PaymentRequiresManualReview = "PaymentRequiresManualReview";

    public const string ProviderReversedOrRefundedExternally = "ReversedOrRefundedExternally";

    public const string ProviderDispute = "ProviderDispute";
}
