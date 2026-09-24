namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>Cross-module scope checks supplied by Catalog.</summary>
public interface IMapDefinitionVenueScope
{
    Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default);
    Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasPublishedEventAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default);
    Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default);
}
