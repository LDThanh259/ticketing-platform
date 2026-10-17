namespace Ticketing.Payment.Contracts;

/// <summary>Verified settlement data source contract. No importer is registered until credentials exist.</summary>
public interface IProviderFeeReconciliationSource
{
    string ProviderName { get; }
    Task<ProviderFeeReport?> FindFeeAsync(string providerTransactionReference, CancellationToken ct);
}

public sealed record ProviderFeeReport(
    long AmountMinor,
    string Currency,
    string Source,
    string ReferenceId,
    DateTime ReportedAt);
