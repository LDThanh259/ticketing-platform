namespace Ticketing.Catalog.Domain.Entities;

/// <summary>One physical seat assigned to a ticket type for one show.</summary>
public sealed class TicketTypeSeatAllocation
{
    private TicketTypeSeatAllocation() { }

    internal TicketTypeSeatAllocation(Guid showId, Guid ticketTypeId, Guid seatDefinitionId)
    {
        ShowId = showId;
        TicketTypeId = ticketTypeId;
        SeatDefinitionId = seatDefinitionId;
    }

    public Guid ShowId { get; private set; }
    public Guid TicketTypeId { get; private set; }
    public Guid SeatDefinitionId { get; private set; }
}
