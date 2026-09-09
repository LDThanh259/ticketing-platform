namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateVenueCommand(
    string Name,
    string? Province,
    string? District,
    string? Ward,
    string? AddressDetail,
    Guid OrganizerId);
