using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Application.Commands;

public sealed record CreateEventCommand(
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
    Guid OrganizerId,
    DateTime StartAt,
    DateTime EndAt,
    bool IsFeatured = false,
    Guid OrganizationId = default,
    Guid? ClientId = null,
    string? Currency = null,
    Dtos.VenueDto? VenueSnapshot = null,
    Dtos.ExternalEventSourceRegistration? ExternalSource = null,
    string? TimeZone = null);
