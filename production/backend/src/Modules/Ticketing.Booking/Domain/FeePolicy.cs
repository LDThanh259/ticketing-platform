using System.Text.Json;

namespace Ticketing.Booking.Domain;

public enum FeePolicyStatus { Draft, Active, Retired }
public enum PlatformFeeType { Percentage, FixedPerOrder, Combined }
public enum FeeBearer { Buyer, Organizer }
public enum FeeRoundingMode { HalfUp, ToEven }
public enum RefundReason { OrganizerCancelled, SystemError, BuyerRequested }
public enum PayoutStatus { Calculated, Reconciled, PayoutScheduled, PayoutConfirmed }

/// <summary>Versioned global fee configuration. Published rows are immutable.</summary>
public sealed class FeePolicy
{
    public Guid Id { get; set; }
    public int Version { get; set; }
    public FeePolicyStatus Status { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public PlatformFeeType? FeeType { get; set; }
    public decimal? PercentageRate { get; set; }
    public long? FixedPerOrderMinor { get; set; }
    public long? MinimumFeeMinor { get; set; }
    public long? MaximumFeeMinor { get; set; }
    public bool? VatEnabled { get; set; }
    public decimal? VatRate { get; set; }
    public FeeRoundingMode RoundingMode { get; set; } = FeeRoundingMode.HalfUp;
    public string CurrencyCodesJson { get; set; } = "[]";
    public FeeBearer? FeeBearer { get; set; }
    public string? RefundFeeRulesJson { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? PublishedBy { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string? ChangeNote { get; set; }

    public IReadOnlyList<string> CurrencyCodes =>
        JsonSerializer.Deserialize<string[]>(CurrencyCodesJson) ?? [];

    public IReadOnlyDictionary<RefundReason, bool> RefundFeeRules
    {
        get
        {
            if (RefundFeeRulesJson is null) return new Dictionary<RefundReason, bool>();
            var stored = JsonSerializer.Deserialize<Dictionary<string, bool>>(RefundFeeRulesJson) ?? [];
            return stored.Where(pair => Enum.TryParse<RefundReason>(pair.Key, true, out _))
                .ToDictionary(pair => Enum.Parse<RefundReason>(pair.Key, true), pair => pair.Value);
        }
    }
}
