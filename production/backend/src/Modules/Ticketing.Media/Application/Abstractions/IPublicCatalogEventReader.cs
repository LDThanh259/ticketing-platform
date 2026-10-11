namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Cross-module check used to authorize anonymous Catalog media delivery.
/// </summary>
public interface IPublicCatalogEventReader
{
    Task<bool> IsPublicAsync(Guid eventId, CancellationToken cancellationToken = default);
    /// <summary>True when the venue has a public offline show with an assigned map.</summary>
    Task<bool> IsPublicVenueAsync(Guid venueId, CancellationToken cancellationToken = default);
    /// <summary>
    /// True only when this exact media image is referenced by any map version
    /// assigned to a public show at the venue.
    /// </summary>
    Task<bool> IsPublicMapImageAsync(
        Guid mediaId,
        Guid venueId,
        CancellationToken cancellationToken = default);
}
