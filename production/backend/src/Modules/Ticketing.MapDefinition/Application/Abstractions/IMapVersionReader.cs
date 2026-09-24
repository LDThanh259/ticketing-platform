using Ticketing.MapDefinition.Api;

namespace Ticketing.MapDefinition.Application.Abstractions;

public interface IMapVersionReader
{
    /// <summary>Read the immutable map payload captured for a version.</summary>
    Task<VenueMapDto?> GetMapAsync(Guid versionId, CancellationToken ct = default);
    /// <summary>Read the current live-map revision used as a publish consistency token.</summary>
    Task<long> GetLiveRevisionAsync(Guid venueId, CancellationToken ct = default);
}
