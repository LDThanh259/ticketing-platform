using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateEventCommand(
    string Title,
    string? Description,
    string? Category,
    EventMode Mode,
    Guid? VenueId,
    Guid? BannerMediaId,
    Guid OrganizerId,
    DateTime StartAt,
    DateTime EndAt);