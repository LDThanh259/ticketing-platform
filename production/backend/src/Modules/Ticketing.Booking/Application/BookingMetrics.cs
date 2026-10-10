using System.Diagnostics.Metrics;

namespace Ticketing.Booking.Application;

internal static class BookingMetrics
{
    private static readonly Meter Meter = new("Ticketing.Booking");
    private static readonly Counter<long> PriceChanged = Meter.CreateCounter<long>(
        "booking_price_changed_total", unit: "orders", description: "Create-order requests rejected because the server price changed");

    public static void RecordPriceChanged() => PriceChanged.Add(1);
}
