using Microsoft.Extensions.Caching.Memory;
using Ticketing.Infrastructure.Caching;
using Xunit;

public class CacheStoreTests
{
    private readonly MemoryCacheStore _store;

    public CacheStoreTests()
    {
        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var lockProvider = new MemoryKeyedLockProvider();
        _store = new MemoryCacheStore(memoryCache, lockProvider);
    }

    [Fact]
    public async Task GetAsync_Miss_ReturnsDefault()
    {
        var result = await _store.GetAsync<string>("missing-key");
        Assert.Null(result);
    }

    [Fact]
    public async Task SetAndGet_Hit_ReturnsStoredValue()
    {
        await _store.SetAsync("key1", "value1", new CacheEntryOptions());
        var result = await _store.GetAsync<string>("key1");
        Assert.Equal("value1", result);
    }

    [Fact]
    public async Task RemoveAsync_DeletesKey()
    {
        await _store.SetAsync("key1", "value1", new CacheEntryOptions());
        await _store.RemoveAsync("key1");
        var result = await _store.GetAsync<string>("key1");
        Assert.Null(result);
    }

    [Fact]
    public async Task TagInvalidation_RemoveByTag_DeletesTaggedKeys()
    {
        await _store.SetAsync("user:1", "data1", new CacheEntryOptions { Tags = new[] { "role:admin", "user:all" } });
        await _store.SetAsync("user:2", "data2", new CacheEntryOptions { Tags = new[] { "role:admin" } });
        await _store.SetAsync("user:3", "data3", new CacheEntryOptions { Tags = new[] { "role:guest" } });

        await _store.RemoveByTagAsync("role:admin");

        Assert.Null(await _store.GetAsync<string>("user:1"));
        Assert.Null(await _store.GetAsync<string>("user:2"));
        Assert.Equal("data3", await _store.GetAsync<string>("user:3"));
    }

    [Fact]
    public async Task GetOrCreateAsync_FactoryThrows_DoesNotCacheAndPropagatesException()
    {
        var factoryCallCount = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await _store.GetOrCreateAsync<string>("err-key", _ =>
            {
                factoryCallCount++;
                throw new InvalidOperationException("Factory failed");
            });
        });

        Assert.Equal(1, factoryCallCount);
        Assert.Null(await _store.GetAsync<string>("err-key"));
    }

    [Fact]
    public async Task GetOrCreateAsync_ConcurrentAccess_ExecutesFactoryOnlyOnce()
    {
        var factoryCallCount = 0;

        var tasks = Enumerable.Range(0, 10).Select(_ => _store.GetOrCreateAsync("concurrent-key", async _ =>
        {
            Interlocked.Increment(ref factoryCallCount);
            await Task.Delay(50);
            return ("computed-value", new CacheEntryOptions());
        }).AsTask()).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, val => Assert.Equal("computed-value", val));
        Assert.Equal(1, factoryCallCount);
    }
}
