namespace Ticketing.Catalog.Application.Commands;

public sealed record CloseTicketTypeCommand(
    Guid TicketTypeId,
    Guid OrganizerId);