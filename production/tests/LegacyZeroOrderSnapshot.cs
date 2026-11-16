using Ticketing.Booking.Domain;

namespace Ticketing.Api.Tests;

/// <summary>
/// Existing payment tests construct orders directly, outside the checkout handler.
/// Model those records as legacy orders whose immutable fee snapshot came from the
/// migration's legacy-zero policy. Organizer payable remains unknown, as it does for
/// historical production orders.
/// </summary>
internal static class LegacyZeroOrderSnapshot
{
    public static Order Apply(Order order)
    {
        order.TicketSubtotalMinor = order.AmountMinor;
        order.PlatformFeeMinor = 0;
        order.VatOnFeeMinor = 0;
        order.BuyerTotalMinor = order.AmountMinor;
        order.FeeBearer = nameof(FeeBearer.Organizer);
        order.FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20");
        order.FeePolicyVersion = 0;
        return order;
    }
}
