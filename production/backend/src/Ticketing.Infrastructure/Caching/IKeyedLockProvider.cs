namespace Ticketing.Infrastructure.Caching;

public interface IKeyedLockProvider
{
    ValueTask<IAsyncDisposable> AcquireAsync(
        string key,
        CancellationToken ct = default);
}
