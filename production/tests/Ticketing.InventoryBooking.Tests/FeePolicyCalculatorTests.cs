using System.Text.Json;
using Ticketing.Booking.Application;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Domain;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class FeePolicyCalculatorTests
{
    [Fact]
    public void Percentage_fee_rounds_once_and_does_not_change_buyer_total_for_organizer_bearer()
    {
        var result = FeePolicyCalculator.Calculate(Policy(PlatformFeeType.Percentage, percentage: 10m), 105, "VND");

        Assert.Equal(11, result.PlatformFeeMinor);
        Assert.Equal(105, result.BuyerTotalMinor);
        Assert.Equal(94, result.OrganizerPayableMinor);
    }

    [Fact]
    public void Usd_fee_calculates_from_cents_without_scaling_the_minor_units_again()
    {
        var policy = Policy(PlatformFeeType.Percentage, percentage: 10m);
        policy.CurrencyCodesJson = JsonSerializer.Serialize(new[] { "USD" });

        var result = FeePolicyCalculator.Calculate(policy, 1_234, "USD");

        Assert.Equal(123, result.PlatformFeeMinor);
        Assert.Equal(1_234, result.BuyerTotalMinor);
        Assert.Equal(1_111, result.OrganizerPayableMinor);
    }

    [Fact]
    public void Fixed_and_combined_fees_are_applied_to_the_whole_order()
    {
        var fixedResult = FeePolicyCalculator.Calculate(Policy(PlatformFeeType.FixedPerOrder, fixedFee: 37), 500, "VND");
        var combinedResult = FeePolicyCalculator.Calculate(Policy(PlatformFeeType.Combined, percentage: 10m, fixedFee: 37), 500, "VND");

        Assert.Equal(37, fixedResult.PlatformFeeMinor);
        Assert.Equal(87, combinedResult.PlatformFeeMinor);
    }

    [Fact]
    public void Min_and_max_are_applied_after_rounding_percentage_plus_fixed_fee()
    {
        var minimum = Policy(PlatformFeeType.Combined, percentage: 1m, fixedFee: 2, minimum: 20);
        var maximum = Policy(PlatformFeeType.Combined, percentage: 10m, fixedFee: 2, maximum: 40);

        Assert.Equal(20, FeePolicyCalculator.Calculate(minimum, 100, "VND").PlatformFeeMinor);
        Assert.Equal(40, FeePolicyCalculator.Calculate(maximum, 1_000, "VND").PlatformFeeMinor);
    }

    [Fact]
    public void Vat_is_reported_separately_and_included_in_platform_fee()
    {
        var result = FeePolicyCalculator.Calculate(Policy(
            PlatformFeeType.FixedPerOrder, fixedFee: 100, vatEnabled: true, vatRate: 10m), 1_000, "VND");

        Assert.Equal(10, result.VatOnFeeMinor);
        Assert.Equal(110, result.PlatformFeeMinor);
        Assert.Equal(890, result.OrganizerPayableMinor);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(15, 2)]
    public void Half_up_rounds_midpoints_away_from_zero(long subtotal, long expectedFee)
    {
        var result = FeePolicyCalculator.Calculate(Policy(PlatformFeeType.Percentage, percentage: 10m), subtotal, "VND");

        Assert.Equal(expectedFee, result.PlatformFeeMinor);
    }

    [Fact]
    public void To_even_rounding_is_supported()
    {
        var policy = Policy(PlatformFeeType.Percentage, percentage: 10m);
        policy.RoundingMode = FeeRoundingMode.ToEven;

        Assert.Equal(2, FeePolicyCalculator.Calculate(policy, 15, "VND").PlatformFeeMinor);
        Assert.Equal(2, FeePolicyCalculator.Calculate(policy, 25, "VND").PlatformFeeMinor);
    }

    [Fact]
    public void Zero_subtotal_has_zero_fee_even_when_minimum_and_vat_are_configured()
    {
        var policy = Policy(PlatformFeeType.FixedPerOrder, fixedFee: 25, minimum: 40, vatEnabled: true, vatRate: 10m);

        var result = FeePolicyCalculator.Calculate(policy, 0, "VND");

        Assert.Equal(0, result.PlatformFeeMinor);
        Assert.Equal(0, result.VatOnFeeMinor);
        Assert.Equal(0, result.BuyerTotalMinor);
        Assert.Equal(0, result.OrganizerPayableMinor);
    }

    [Fact]
    public void Unsupported_currency_fails_closed_instead_of_using_zero_fee()
    {
        var policy = Policy(PlatformFeeType.FixedPerOrder, fixedFee: 0);
        policy.CurrencyCodesJson = JsonSerializer.Serialize(new[] { "VND" });

        var error = Assert.Throws<UnsupportedFeeCurrencyException>(
            () => FeePolicyCalculator.Calculate(policy, 100, "USD"));

        Assert.Equal("USD", error.Currency);
    }

    [Fact]
    public void Validation_rejects_bad_ranges_and_missing_refund_rules()
    {
        var policy = Policy(PlatformFeeType.Percentage, percentage: 101m, minimum: 20, maximum: 10);
        policy.RefundFeeRulesJson = "{}";
        policy.Status = FeePolicyStatus.Draft;

        var errors = FeePolicyRules.Validate(policy);

        Assert.Contains(errors, error => error.Contains("PercentageRate", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("cannot exceed", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("refund rule", StringComparison.Ordinal));
    }

    [Fact]
    public void Order_idempotency_fingerprint_includes_the_accepted_fee_policy_version()
    {
        var buyer = new BuyerSnapshot("Buyer", "buyer@example.test", "0900123456", "terms-v1");
        var holdId = Guid.NewGuid();
        var versionOne = BookingIdempotencyStore.ComputeOrderFingerprint(holdId, buyer, 100, 1);
        var sameHoldVersionTwo = BookingIdempotencyStore.ComputeOrderFingerprint(holdId, buyer, 100, 2);
        var differentCurrency = BookingIdempotencyStore.ComputeOrderFingerprint(holdId, buyer, 100, 1, "USD");

        Assert.NotEqual(versionOne, sameHoldVersionTwo);
        Assert.NotEqual(versionOne, differentCurrency);
    }

    private static FeePolicy Policy(
        PlatformFeeType type,
        decimal? percentage = null,
        long? fixedFee = null,
        long? minimum = null,
        long? maximum = null,
        bool vatEnabled = false,
        decimal? vatRate = null) => new()
    {
        Version = 1,
        Status = FeePolicyStatus.Active,
        EffectiveFrom = DateTime.UtcNow,
        FeeType = type,
        PercentageRate = percentage,
        FixedPerOrderMinor = fixedFee,
        MinimumFeeMinor = minimum,
        MaximumFeeMinor = maximum,
        VatEnabled = vatEnabled,
        VatRate = vatRate,
        RoundingMode = FeeRoundingMode.HalfUp,
        CurrencyCodesJson = JsonSerializer.Serialize(new[] { "VND" }),
        FeeBearer = FeeBearer.Organizer,
        RefundFeeRulesJson = JsonSerializer.Serialize(Enum.GetValues<RefundReason>()
            .ToDictionary(reason => reason.ToString(), _ => false))
    };
}
