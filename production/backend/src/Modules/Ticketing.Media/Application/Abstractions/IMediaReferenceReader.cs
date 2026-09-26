namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Cross-module reference check used to protect durable media assets from
/// deletion while an immutable map version still points at them.
/// </summary>
public interface IMediaReferenceReader
{
    Task<bool> IsMapImageReferencedAsync(
        Guid mediaId,
        Guid? venueId = null,
        CancellationToken cancellationToken = default);
}
