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
}
