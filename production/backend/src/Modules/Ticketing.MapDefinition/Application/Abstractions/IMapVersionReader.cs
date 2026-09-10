namespace Ticketing.MapDefinition.Application.Abstractions;

public interface IMapVersionReader
{
    Task<Guid?> GetVenueIdAsync(Guid versionId, CancellationToken ct = default);
}
