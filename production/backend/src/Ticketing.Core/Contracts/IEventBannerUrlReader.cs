namespace Ticketing.Core.Contracts;

/// <summary>Resolves a public event banner to a stable URL suitable for email HTML.</summary>
public interface IEventBannerUrlReader
{
    Task<string?> GetUrlAsync(
        Guid eventId,
        Guid? mediaId,
        CancellationToken cancellationToken = default);
}
