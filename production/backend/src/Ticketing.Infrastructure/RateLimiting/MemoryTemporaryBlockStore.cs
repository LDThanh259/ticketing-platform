using System.Collections.Concurrent;
using Ticketing.Infrastructure.Caching;

namespace Ticketing.Infrastructure.RateLimiting;

public sealed class MemoryTemporaryBlockStore : ITemporaryBlockStore
{
    private sealed class BlockEntry
    {
        public DateTimeOffset BlockedUntil { get; init; }
    }

    private readonly IKeyedLockProvider _lockProvider;
    private readonly ConcurrentDictionary<string, BlockEntry> _blocks = new();

    public MemoryTemporaryBlockStore(IKeyedLockProvider lockProvider)
    {
        _lockProvider = lockProvider ?? throw new ArgumentNullException(nameof(lockProvider));
    }

    public async ValueTask<bool> IsBlockedAsync(string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var lockKey = $"block:{key}";
        await using var lease = await _lockProvider.AcquireAsync(lockKey, ct);

        if (_blocks.TryGetValue(key, out var entry))
        {
            if (entry.BlockedUntil > DateTimeOffset.UtcNow)
            {
                return true;
            }

            // Lazy prune expired entry
            _blocks.TryRemove(key, out _);
        }

        return false;
    }

    public async ValueTask BlockAsync(string key, TimeSpan duration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var lockKey = $"block:{key}";
        await using var lease = await _lockProvider.AcquireAsync(lockKey, ct);

        _blocks[key] = new BlockEntry
        {
            BlockedUntil = DateTimeOffset.UtcNow.Add(duration)
        };
    }

    public async ValueTask ResetAsync(string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var lockKey = $"block:{key}";
        await using var lease = await _lockProvider.AcquireAsync(lockKey, ct);

        _blocks.TryRemove(key, out _);
    }
}
