using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Media.Application.Abstractions;
using Ticketing.MapDefinition.Infrastructure.Persistence;

namespace Ticketing.MapDefinition.Infrastructure.Services;

/// <summary>
/// Checks the live venue image and durable map-version snapshots before Media
/// is allowed to delete an asset. It intentionally does not depend on public
/// visibility: historical immutable versions also retain their background image.
/// </summary>
public sealed class MapImageReferenceReader(MapDefinitionDbContext db) : IMediaReferenceReader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> IsMapImageReferencedAsync(
        Guid mediaId,
        Guid? venueId = null,
        CancellationToken cancellationToken = default)
    {
        if (mediaId == Guid.Empty) return false;

        // The live venue image is not a snapshot yet, so it must also retain the asset.
        var liveImageQuery = db.VenueMapImages.AsNoTracking();
        if (venueId is { } liveVenueId)
            liveImageQuery = liveImageQuery.Where(image => image.CatalogVenueId == liveVenueId);
        var liveImageUrls = await liveImageQuery
            .Select(image => image.MapImageUrl)
            .ToListAsync(cancellationToken);
        if (liveImageUrls.Any(url => TryParseMediaId(url) == mediaId))
            return true;

        var query = db.MapVersions.AsNoTracking();
        if (venueId is { } id)
            query = query.Where(version => version.CatalogVenueId == id);

        var snapshots = await query
            .Select(version => version.SnapshotJson)
            .ToListAsync(cancellationToken);
        foreach (var snapshot in snapshots)
        {
            try
            {
                var map = JsonSerializer.Deserialize<VenueMapDto>(snapshot, JsonOptions);
                if (map is null)
                    return true;
                if (TryParseMediaId(map.MapImageUrl) == mediaId)
                    return true;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
            {
                // Fail closed: a snapshot we cannot inspect may still reference the asset.
                return true;
            }
        }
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
