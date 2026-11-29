namespace Ticketing.Core.Contracts;

/// <summary>Catalog checks this before replacing a draft map; inventory is never deleted implicitly.</summary>
public interface IShowInventoryUsageProbe
{
    Task<bool> HasInventoryAsync(Guid showId, CancellationToken cancellationToken = default);
}
