using Ticketing.Infrastructure.Caching;
using Ticketing.Infrastructure.RateLimiting;
using Xunit;

public class RateLimiterPrimitivesTests
{
    private readonly MemoryKeyedLockProvider _lockProvider = new();
    private readonly MemoryFixedWindowRateLimiter _limiter;
    private readonly MemoryTemporaryBlockStore _blockStore;

    public RateLimiterPrimitivesTests()
    {
        _limiter = new MemoryFixedWindowRateLimiter(_lockProvider);
        _blockStore = new MemoryTemporaryBlockStore(_lockProvider);
    }

    [Fact]
    public async Task FixedWindowRateLimiter_AllowsWithinLimit_AndRejectsWhenExceeded()
    {
        var key = "user:123";
        var limit = 3;
        var window = TimeSpan.FromMinutes(1);

        for (var i = 0; i < limit; i++)
        {
            var res = await _limiter.ConsumeAsync(key, limit, window);
            Assert.True(res.Allowed);
            Assert.Equal(limit - 1 - i, res.Remaining);
        }

        var blocked = await _limiter.ConsumeAsync(key, limit, window);
        Assert.False(blocked.Allowed);
        Assert.Equal(0, blocked.Remaining);
        Assert.NotNull(blocked.RetryAfter);
        Assert.True(blocked.RetryAfter > TimeSpan.Zero);
    }

    [Fact]
    public async Task FixedWindowRateLimiter_ResetsAfterWindowExpires()
    {
        var key = "user:reset";
        var limit = 2;
        var window = TimeSpan.FromMilliseconds(100);

        await _limiter.ConsumeAsync(key, limit, window);
        await _limiter.ConsumeAsync(key, limit, window);

        var third = await _limiter.ConsumeAsync(key, limit, window);
        Assert.False(third.Allowed);

        await Task.Delay(TimeSpan.FromMilliseconds(150));

        var afterWindow = await _limiter.ConsumeAsync(key, limit, window);
        Assert.True(afterWindow.Allowed);
        Assert.Equal(1, afterWindow.Remaining);
    }

    [Fact]
    public async Task TemporaryBlockStore_BlocksAndResets()
    {
        var key = "ip:1.2.3.4";

        Assert.False(await _blockStore.IsBlockedAsync(key));

        await _blockStore.BlockAsync(key, TimeSpan.FromMinutes(1));
        Assert.True(await _blockStore.IsBlockedAsync(key));

        await _blockStore.ResetAsync(key);
        Assert.False(await _blockStore.IsBlockedAsync(key));
    }

    [Fact]
    public async Task TemporaryBlockStore_ExpiresBlock_LazyPrunes()
    {
        var key = "ip:short-block";

        await _blockStore.BlockAsync(key, TimeSpan.FromMilliseconds(100));
        Assert.True(await _blockStore.IsBlockedAsync(key));

        await Task.Delay(TimeSpan.FromMilliseconds(150));
        Assert.False(await _blockStore.IsBlockedAsync(key));
    }
}
