using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Money;

namespace Ticketing.Booking.Application;

public static class FeePolicyRules
{
    public static IReadOnlyList<string> Validate(FeePolicy policy)
    {
        var errors = new List<string>();
        if (policy.Status != FeePolicyStatus.Draft) errors.Add("Only a draft can be validated or published.");
        if (policy.FeeType is null) errors.Add("FeeType is required.");
        if (policy.FeeBearer != Ticketing.Booking.Domain.FeeBearer.Organizer) errors.Add("Only Organizer fee bearer is currently allowed.");
        if (policy.PercentageRate is < 0 or > 100) errors.Add("PercentageRate must be between 0 and 100.");
        if (policy.FixedPerOrderMinor < 0) errors.Add("FixedPerOrderMinor cannot be negative.");
        if (policy.MinimumFeeMinor < 0) errors.Add("MinimumFeeMinor cannot be negative.");
        if (policy.MaximumFeeMinor < 0) errors.Add("MaximumFeeMinor cannot be negative.");
        if (policy.MinimumFeeMinor is { } min && policy.MaximumFeeMinor is { } max && min > max)
            errors.Add("MinimumFeeMinor cannot exceed MaximumFeeMinor.");
        if (policy.VatEnabled is null) errors.Add("VatEnabled must be explicitly configured.");
        if (policy.VatEnabled == true && policy.VatRate is null) errors.Add("VatRate is required when VAT is enabled.");
        if (policy.VatRate is < 0 or > 100) errors.Add("VatRate must be between 0 and 100.");

        switch (policy.FeeType)
        {
            case PlatformFeeType.Percentage when policy.PercentageRate is null:
                errors.Add("PercentageRate is required for Percentage fee type.");
                break;
            case PlatformFeeType.FixedPerOrder when policy.FixedPerOrderMinor is null:
                errors.Add("FixedPerOrderMinor is required for FixedPerOrder fee type.");
                break;
            case PlatformFeeType.Combined when policy.PercentageRate is null || policy.FixedPerOrderMinor is null:
                errors.Add("Combined fee type requires both percentage and fixed values.");
                break;
        }

        var currencies = policy.CurrencyCodes;
        if (currencies.Count == 0) errors.Add("At least one supported currency is required.");
        if (currencies.Any(code => code.Length != 3 || code.Any(ch => ch is < 'A' or > 'Z')
            || !CurrencyCatalog.IsSupported(code)))
            errors.Add("Currency codes must be supported ISO currency codes in uppercase.");
        if (currencies.Distinct(StringComparer.OrdinalIgnoreCase).Count() != currencies.Count)
            errors.Add("Currency codes must be unique.");

        var configuredRefundRules = policy.RefundFeeRulesJson is null
            ? new Dictionary<string, bool>()
            : JsonSerializer.Deserialize<Dictionary<string, bool>>(policy.RefundFeeRulesJson) ?? [];
        var canonicalRefundRuleNames = Enum.GetNames<RefundReason>().ToHashSet(StringComparer.Ordinal);
        if (configuredRefundRules.Keys.Any(name => !canonicalRefundRuleNames.Contains(name)))
            errors.Add("Refund fee rule names must match the RefundReason enum names exactly.");
        if (canonicalRefundRuleNames.Any(name => !configuredRefundRules.ContainsKey(name)))
            errors.Add("A platform-fee refund rule is required for every refund reason.");
        return errors;
    }
}

public sealed class FeePolicyService(BookingDbContext db)
{
    public async Task<FeePolicy?> GetActiveForCurrencyAsync(string currency, DateTime now, CancellationToken ct = default)
    {
        var active = await db.FeePolicies.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Status == FeePolicyStatus.Active && p.EffectiveFrom <= now
                && (p.EffectiveTo == null || p.EffectiveTo > now), ct);
        return active?.CurrencyCodes.Contains(currency, StringComparer.OrdinalIgnoreCase) == true ? active : null;
    }

    public async Task<IReadOnlyList<FeePolicy>> ListAsync(CancellationToken ct = default) =>
        await db.FeePolicies.AsNoTracking().OrderByDescending(p => p.Version).ToListAsync(ct);

    public Task<FeePolicy?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.FeePolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
}
