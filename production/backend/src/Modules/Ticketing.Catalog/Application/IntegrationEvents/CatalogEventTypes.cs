using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Application.IntegrationEvents;

/// <summary>
/// Event type constants cho outbox_messages.event_type.
/// </summary>
public static class CatalogEventTypes
{
    public const string EventPublished = "catalog.event.published";
    public const string EventCancelled = "catalog.event.cancelled";
    public const string ShowCancelled = "catalog.show.cancelled";
    public const string TicketTypeClosed = "catalog.tickettype.closed";
}