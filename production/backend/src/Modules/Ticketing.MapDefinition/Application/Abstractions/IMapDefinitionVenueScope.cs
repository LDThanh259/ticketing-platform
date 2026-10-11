namespace Ticketing.MapDefinition.Application.Abstractions;

/// <summary>Cross-module scope checks supplied by Catalog.</summary>
public interface IMapDefinitionVenueScope
{
    Task<Guid?> GetVenueOwnerIdAsync(Guid venueId, CancellationToken ct = default);
    Task<Guid?> GetVenueOrganizationIdAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasPublishedEventAsync(Guid venueId, CancellationToken ct = default);
    Task<bool> HasTicketTypeReferenceAsync(Guid sectionId, CancellationToken ct = default);
    /// <summary>True when the venue has a public offline show with an assigned map version.</summary>
    Task<bool> IsVenuePublicAsync(Guid venueId, CancellationToken ct = default);
    /// <summary>True when a publicly visible, non-cancelled show uses this immutable version.</summary>
    Task<bool> IsVersionAssignedToPublicShowAsync(Guid versionId, CancellationToken ct = default);
    /// <summary>
    /// True for a legacy/unassigned compatibility show: a public offline, non-cancelled
    /// show with <c>MapVersionId == null</c>. This is not an age-based rule.
    /// </summary>
    Task<bool> IsLegacyPublicShowAsync(Guid showId, Guid venueId, CancellationToken ct = default);
    /// <summary>Maximum aggregate ticket capacity for one show using the section.</summary>
    Task<int?> GetMaxTicketTypeCapacityAsync(Guid sectionId, CancellationToken ct = default);
    /// <summary>Serializes a live-map write with Catalog event publication for this venue.</summary>
    Task<T> ExecuteWithVenueWriteLockAsync<T>(Guid venueId, Func<Task<T>> action, CancellationToken ct = default);
}
