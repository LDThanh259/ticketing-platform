using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateEventCommand(
    Guid EventId,
    string Title,
    string? Description,
    string? Category,
    EventMode Mode,
    Guid? VenueId,
    Guid? BannerMediaId,
    string? OrganizerName,
    string? OrganizerInfo,
    Guid? OrganizerLogoMediaId,
    DateTime StartAt,
    DateTime EndAt);