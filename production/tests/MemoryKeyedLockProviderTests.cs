using Ticketing.Infrastructure.Caching;
using Xunit;

public class MemoryKeyedLockProviderTests
{
    [Fact]
    public async Task AcquireAsync_MutualExclusion_EnforcedForSameKey()
    {
        var provider = new MemoryKeyedLockProvider();
        var key = "test-key";
        var counter = 0;
        var inCriticalSection = false;

        var tasks = Enumerable.Range(0, 10).Select(async _ =>
        {
            await using var lease = await provider.AcquireAsync(key);
            Assert.False(inCriticalSection);
            inCriticalSection = true;
            await Task.Delay(10);
            counter++;
            inCriticalSection = false;
        }).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(10, counter);
        Assert.Equal(0, provider.ActiveKeyCount);
    }

    [Fact]
    public async Task AcquireAsync_DifferentKeys_CanExecuteConcurrently()
    {
        var provider = new MemoryKeyedLockProvider();
        var key1 = "key-1";
        var key2 = "key-2";

        var tcs1 = new TaskCompletionSource();
        var tcs2 = new TaskCompletionSource();

        var task1 = Task.Run(async () =>
        {
            await using var lease = await provider.AcquireAsync(key1);
            tcs1.SetResult();
            await tcs2.Task;
        });

        var task2 = Task.Run(async () =>
        {
            await tcs1.Task;
            await using var lease = await provider.AcquireAsync(key2);
            tcs2.SetResult();
        });

        await Task.WhenAll(task1, task2);

        Assert.Equal(0, provider.ActiveKeyCount);
    }

    [Fact]
    public async Task AcquireAsync_Cancelled_DoesNotLeakLockOrSemaphore()
    {
        var provider = new MemoryKeyedLockProvider();
        var key = "cancel-key";

        var lease1 = await provider.AcquireAsync(key);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await provider.AcquireAsync(key, cts.Token);
        });

        await lease1.DisposeAsync();

        Assert.Equal(0, provider.ActiveKeyCount);
    }
}
