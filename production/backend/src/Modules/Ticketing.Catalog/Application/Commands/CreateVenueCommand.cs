namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateVenueCommand(
    string Name,
    string? Province,
    string? District,
    string? Ward,
    string? AddressDetail,
    Guid OrganizerId,
    Guid OrganizationId = default,
    Guid? ClientId = null,
    string? TimeZone = null);
