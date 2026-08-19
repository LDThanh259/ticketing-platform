namespace Ticketing.Infrastructure.Caching;

public interface ICacheStore
{
    ValueTask<T?> GetAsync<T>(string key, CancellationToken ct = default);

    ValueTask SetAsync<T>(
        string key,
        T value,
        CacheEntryOptions options,
        CancellationToken ct = default);

    ValueTask<T> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<(T Value, CacheEntryOptions Options)>> factory,
        CancellationToken ct = default);

    ValueTask RemoveAsync(string key, CancellationToken ct = default);

    ValueTask RemoveByTagAsync(string tag, CancellationToken ct = default);
}
