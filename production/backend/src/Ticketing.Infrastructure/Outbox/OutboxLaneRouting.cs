namespace Ticketing.Infrastructure.Outbox;

public static class OutboxLaneRouting
{
    public static IReadOnlyList<string> MoneyEventTypes { get; } = Array.AsReadOnly(new[]
    {
        "payment.confirmed", "payment.refunded", "payment.paypal_webhook_received"
    });

    public static bool IsMoneyEvent(string eventType) =>
        MoneyEventTypes.Contains(eventType, StringComparer.Ordinal);
}
