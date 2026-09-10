namespace Ticketing.Core.Contracts.IntegrationEvents;

/// <summary>
/// Event type constants cho outbox_messages.event_type (Catalog module).
/// Đặt ở Core để cả Catalog (publisher) và Inventory (consumer) reference được
/// mà không phải reference chéo module (phase0 decision: event contracts trong Core).
/// </summary>
public static class CatalogEventTypes
{
    public const string EventPublished = "catalog.event.published";
    public const string EventRejected = "catalog.event.rejected";
    public const string EventCancelled = "catalog.event.cancelled";
    public const string ShowCancelled = "catalog.show.cancelled";
    public const string TicketTypeClosed = "catalog.tickettype.closed";
}
