using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Ticketing.Infrastructure.Caching;

public interface IMemoryCacheStore : ICacheStore
{
}

public sealed class MemoryCacheStore : IMemoryCacheStore
{
    private readonly IMemoryCache _memoryCache;
    private readonly IKeyedLockProvider _lockProvider;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _tagMap = new();

    public MemoryCacheStore(IMemoryCache memoryCache, IKeyedLockProvider lockProvider)
    {
        _memoryCache = memoryCache ?? throw new ArgumentNullException(nameof(memoryCache));
        _lockProvider = lockProvider ?? throw new ArgumentNullException(nameof(lockProvider));
    }

    public ValueTask<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_memoryCache.TryGetValue(key, out object? value))
        {
            if (value is T typedValue)
            {
                return ValueTask.FromResult<T?>(typedValue);
            }
            if (value is null)
            {
                return ValueTask.FromResult<T?>(default);
            }
        }
        return ValueTask.FromResult<T?>(default);
    }

    public ValueTask SetAsync<T>(
        string key,
        T value,
        CacheEntryOptions options,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(key);

        var entryOptions = new MemoryCacheEntryOptions();
        if (options.AbsoluteExpirationRelativeToNow.HasValue)
        {
            entryOptions.SetAbsoluteExpiration(options.AbsoluteExpirationRelativeToNow.Value);
        }
        if (options.SlidingExpiration.HasValue)
        {
            entryOptions.SetSlidingExpiration(options.SlidingExpiration.Value);
        }
        if (options.Size.HasValue)
        {
            entryOptions.SetSize(options.Size.Value);
        }

        _memoryCache.Set(key, value, entryOptions);

        if (options.Tags != null && options.Tags.Count > 0)
        {
            foreach (var tag in options.Tags)
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                var keys = _tagMap.GetOrAdd(tag, _ => new ConcurrentDictionary<string, byte>());
                keys[key] = 0;
            }
        }

        return ValueTask.CompletedTask;
    }

    public async ValueTask<T> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<(T Value, CacheEntryOptions Options)>> factory,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(factory);

        if (_memoryCache.TryGetValue(key, out object? cachedVal))
        {
            if (cachedVal is T typedVal)
            {
                return typedVal;
            }
            if (cachedVal is null && default(T) is null)
            {
                return (T)cachedVal!;
            }
        }

        await using var lease = await _lockProvider.AcquireAsync(key, ct);

        if (_memoryCache.TryGetValue(key, out object? doubleCheckedVal))
        {
            if (doubleCheckedVal is T typedVal)
            {
                return typedVal;
            }
            if (doubleCheckedVal is null && default(T) is null)
            {
                return (T)doubleCheckedVal!;
            }
        }

        var (createdValue, options) = await factory(ct);

        await SetAsync(key, createdValue, options, ct);

        return createdValue;
    }

    public ValueTask RemoveAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(key);

        _memoryCache.Remove(key);
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveByTagAsync(string tag, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(tag);

        if (_tagMap.TryRemove(tag, out var keys))
        {
            foreach (var key in keys.Keys)
            {
                _memoryCache.Remove(key);
            }
        }

        return ValueTask.CompletedTask;
    }
}
