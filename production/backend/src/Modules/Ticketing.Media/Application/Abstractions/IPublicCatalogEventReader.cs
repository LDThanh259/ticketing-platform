namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Cross-module check used to authorize anonymous Catalog media delivery.
/// </summary>
public interface IPublicCatalogEventReader
{
    Task<bool> IsPublicAsync(Guid eventId, CancellationToken cancellationToken = default);
}
