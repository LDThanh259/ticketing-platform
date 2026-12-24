using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateEventCommand(
    Guid EventId,
    string Title,
    string? Description,
    IReadOnlyList<string> CategorySlugs,
    EventMode Mode,
    Guid? VenueId,
    Guid? BannerMediaId,
    Guid? BannerMobileMediaId,
    string? DeliveryMode,
    string? RefundPolicy,
    string? SupportContactName,
    string? SupportContactPhone,
    string? SeoKeywords,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder,
    string? BankBranch,
    string? OrganizerName,
    string? OrganizerInfo,
    Guid? OrganizerLogoMediaId,
    DateTime StartAt,
    DateTime EndAt,
    bool? IsFeatured = null,
    Guid OrganizationId = default,
    string? Currency = null,
    Dtos.VenueDto? VenueSnapshot = null,
    string? TimeZone = null);
