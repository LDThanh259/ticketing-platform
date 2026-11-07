using Ticketing.Catalog.Domain.Enums;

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
    string? Description,
    Guid? ImageMediaId,
    DateTime SaleStartAt,
    DateTime SaleEndAt,
    Guid OrganizationId = default,
    Guid? ClientId = null,
    IReadOnlyList<Guid>? SeatDefinitionIds = null,
    TicketSalesMode? SalesMode = null,
    int? PlannedCapacity = null);
