namespace Ticketing.Catalog.Domain.Entities;

/// <summary>One physical seat assigned to a ticket type for one show.</summary>
public sealed class TicketTypeSeatAllocation
{
    private TicketTypeSeatAllocation() { }

    internal TicketTypeSeatAllocation(Guid showId, Guid ticketTypeId, Guid seatDefinitionId, Guid? sectionId = null)
    {
        ShowId = showId;
        TicketTypeId = ticketTypeId;
        SeatDefinitionId = seatDefinitionId;
        SectionId = sectionId ?? Guid.Empty;
    }

    public Guid ShowId { get; private set; }
    public Guid TicketTypeId { get; private set; }
    public Guid SeatDefinitionId { get; private set; }
    public Guid SectionId { get; private set; }
}
