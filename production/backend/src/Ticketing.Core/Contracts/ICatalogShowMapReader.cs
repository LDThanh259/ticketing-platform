using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Core.Contracts;

/// <summary>Show-owned layout for inventory provisioning and seat validation. Venue templates are never a fallback.</summary>
public interface ICatalogShowMapReader
{
    Task<VenueMapDto?> GetShowMapAsync(Guid showId, CancellationToken cancellationToken = default);
}
