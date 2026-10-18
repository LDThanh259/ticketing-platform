using System.Text.Json;
using Ticketing.Booking.Domain;

namespace Ticketing.Booking.Application;

public sealed record FeeCalculationSnapshot(
    long TicketSubtotalMinor,
    long PlatformFeeMinor,
    long VatOnFeeMinor,
    long BuyerTotalMinor,
    long OrganizerPayableMinor,
    FeeBearer FeeBearer,
    FeePolicy Policy,
    string ParametersJson);

public static class FeePolicyCalculator
{
    public static FeeCalculationSnapshot Calculate(FeePolicy policy, long ticketSubtotalMinor, string currency)
    {
        if (ticketSubtotalMinor < 0) throw new ArgumentOutOfRangeException(nameof(ticketSubtotalMinor));
        var supported = policy.CurrencyCodes;
        if (!supported.Contains(currency, StringComparer.OrdinalIgnoreCase))
            throw new UnsupportedFeeCurrencyException(currency, policy.Version);

        if (policy.FeeBearer != Ticketing.Booking.Domain.FeeBearer.Organizer)
            throw new InvalidOperationException("Only Organizer fee bearer is currently supported.");
        if (ticketSubtotalMinor == 0)
            return Snapshot(policy, 0, 0, 0, currency);

        decimal raw = policy.FeeType switch
        {
            PlatformFeeType.Percentage when policy.PercentageRate is { } rate => ticketSubtotalMinor * rate / 100m,
            PlatformFeeType.FixedPerOrder when policy.FixedPerOrderMinor is { } fixedFee => fixedFee,
            PlatformFeeType.Combined when policy.PercentageRate is { } rate && policy.FixedPerOrderMinor is { } fixedFee
                => ticketSubtotalMinor * rate / 100m + fixedFee,
            _ => throw new InvalidOperationException("The active fee policy is incomplete.")
        };

        var baseFee = Round(raw, policy.RoundingMode);
        if (policy.MinimumFeeMinor is { } minimum) baseFee = Math.Max(baseFee, minimum);
        if (policy.MaximumFeeMinor is { } maximum) baseFee = Math.Min(baseFee, maximum);
        var vat = policy.VatEnabled == true
            ? Round(baseFee * (policy.VatRate ?? throw new InvalidOperationException("VAT rate is missing.")) / 100m, policy.RoundingMode)
            : 0;

        return Snapshot(policy, ticketSubtotalMinor, checked(baseFee + vat), vat, currency);
    }

    private static FeeCalculationSnapshot Snapshot(FeePolicy policy, long subtotal, long fee, long vat, string currency)
    {
        var bearer = policy.FeeBearer!.Value;
        var parameters = JsonSerializer.Serialize(new
        {
            policy.FeeType,
            policy.PercentageRate,
            policy.FixedPerOrderMinor,
            policy.MinimumFeeMinor,
            policy.MaximumFeeMinor,
            policy.VatEnabled,
            policy.VatRate,
            policy.RoundingMode,
            Currency = currency,
            policy.FeeBearer,
            RefundFeeRulesJson = policy.CanonicalRefundFeeRulesJson
        });
        var buyerTotal = bearer == Ticketing.Booking.Domain.FeeBearer.Organizer ? subtotal : checked(subtotal + fee);
        return new FeeCalculationSnapshot(subtotal, fee, vat, buyerTotal, subtotal - fee, bearer, policy, parameters);
    }

    private static long Round(decimal amount, FeeRoundingMode mode) => checked((long)decimal.Round(
        amount,
        0,
        mode == FeeRoundingMode.HalfUp ? MidpointRounding.AwayFromZero : MidpointRounding.ToEven));
}

public sealed class UnsupportedFeeCurrencyException(string currency, int policyVersion)
    : Exception($"No active fee policy supports currency '{currency}'.")
{
    public string Currency { get; } = currency;
    public int PolicyVersion { get; } = policyVersion;
}
