namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateTicketTypeCommand(
    Guid ShowId,
    Guid OrganizerId,
    Guid? SeatMapSectionId,
    string Name,
    decimal Price,
    int Capacity,
    int MinPerOrder,
    int MaxPerOrder,
    DateTime SaleStartAt,
    DateTime SaleEndAt);