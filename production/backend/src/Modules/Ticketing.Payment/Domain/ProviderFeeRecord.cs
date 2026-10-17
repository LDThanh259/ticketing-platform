namespace Ticketing.Payment.Domain;

public enum ProviderFeeStatus { Unknown, Reported, Reconciled }

public sealed class ProviderFeeRecord
{
    public Guid Id { get; set; }
    public Guid PaymentAttemptId { get; set; }
    public long? AmountMinor { get; set; }
    public string Currency { get; set; } = string.Empty;
    public ProviderFeeStatus Status { get; set; }
    public string? Source { get; set; }
    public string? ReferenceId { get; set; }
    public DateTime? ReportedAt { get; set; }
    public PaymentAttempt? PaymentAttempt { get; set; }
}
