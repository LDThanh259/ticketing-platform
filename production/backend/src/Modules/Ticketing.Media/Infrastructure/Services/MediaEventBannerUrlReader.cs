using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Infrastructure.Persistence;

namespace Ticketing.Media.Infrastructure.Services;

/// <summary>Builds the stable public thumbnail URL for a configured event banner.</summary>
public sealed class MediaEventBannerUrlReader(
    MediaDbContext db,
    IPublicCatalogEventReader publicEvents,
    IConfiguration configuration) : IEventBannerUrlReader
{
    public async Task<string?> GetUrlAsync(
        Guid eventId,
        Guid? mediaId,
        CancellationToken cancellationToken = default)
    {
        if (eventId == Guid.Empty || mediaId is not { } id || id == Guid.Empty)
            return null;

        var isPublicImage = await db.MediaAssets.AsNoTracking()
            .AnyAsync(a => a.Id == id
                           && a.OwnerModule == "Catalog"
                           && a.OwnerEntityId == eventId
                           && a.Visibility == "Public"
                           && a.Status == MediaStatus.Ready
                           && a.Kind == MediaKind.Image,
                cancellationToken);
        if (!isPublicImage || !await publicEvents.IsPublicAsync(eventId, cancellationToken))
            return null;

        var publicOrigin = configuration["Frontend:BaseUrl"];
        if (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var baseUri))
            return null;

        return new Uri(baseUri, $"/api/media/{id:D}/thumbnail").AbsoluteUri;
    }
}
