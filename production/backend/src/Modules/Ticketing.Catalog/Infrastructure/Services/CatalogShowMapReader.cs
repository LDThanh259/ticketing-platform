using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Catalog.Infrastructure.Services;

public sealed class CatalogShowMapReader(ShowMapService showMaps) : ICatalogShowMapReader
{
    public Task<VenueMapDto?> GetShowMapAsync(Guid showId, CancellationToken ct = default)
        => showMaps.GetMapAsync(showId, ct);
}
