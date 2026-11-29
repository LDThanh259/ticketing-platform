using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Catalog.Infrastructure.Services;

public sealed class PublicCatalogEventReader(
    ICatalogRepository repository,
    IMapVersionReader? legacyMapVersions = null) : IPublicCatalogEventReader
{
    private readonly IMapVersionReader? _legacyMapVersions = legacyMapVersions;
    public async Task<bool> IsPublicAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var eventAggregate = await repository.GetEventByIdAsync(eventId, cancellationToken);
        return eventAggregate is not null
            && eventAggregate.Status is EventStatus.Published or EventStatus.Completed;
    }

    public Task<bool> IsPublicVenueAsync(Guid venueId, CancellationToken cancellationToken = default)
        => repository.HasPublicEventForVenueAsync(venueId, cancellationToken);

    public async Task<bool> IsPublicMapImageAsync(
        Guid mediaId,
        Guid venueId,
        CancellationToken cancellationToken = default)
    {
        if (mediaId == Guid.Empty || venueId == Guid.Empty) return false;
        _ = _legacyMapVersions;
        var urls = await repository.GetPublicShowMapImageUrlsAsync(venueId, cancellationToken);
        if (urls.Any(url => TryParseMediaId(url) == mediaId)) return true;

        return false;
    }

    private static Guid TryParseMediaId(string? url)
    {
        const string prefix = "/api/media/";
        const string suffix = "/download";
        if (string.IsNullOrWhiteSpace(url)
            || !url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return Guid.Empty;
        return Guid.TryParse(url[prefix.Length..^suffix.Length], out var id) ? id : Guid.Empty;
    }
}