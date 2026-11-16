using Ticketing.Booking.Domain;

namespace Ticketing.InventoryBooking.Tests;

internal static class LegacyZeroOrderSnapshot
{
    public static readonly Guid FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20");

    public static Order Apply(Order order)
    {
        order.TicketSubtotalMinor = order.AmountMinor;
        order.PlatformFeeMinor = 0;
        order.VatOnFeeMinor = 0;
        order.BuyerTotalMinor = order.AmountMinor;
        order.FeeBearer = nameof(FeeBearer.Organizer);
        order.FeePolicyId = FeePolicyId;
        order.FeePolicyVersion = 0;
        return order;
    }
}
