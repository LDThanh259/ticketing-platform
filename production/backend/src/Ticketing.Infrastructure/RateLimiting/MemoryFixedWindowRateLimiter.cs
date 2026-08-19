using System.Collections.Concurrent;
using Ticketing.Infrastructure.Caching;

namespace Ticketing.Infrastructure.RateLimiting;

public sealed class MemoryFixedWindowRateLimiter : IFixedWindowRateLimiter
{
    private sealed class WindowState
    {
        public DateTimeOffset WindowStart { get; set; }
        public int Count { get; set; }
    }

    private readonly IKeyedLockProvider _lockProvider;
    private readonly ConcurrentDictionary<string, WindowState> _states = new();

    public MemoryFixedWindowRateLimiter(IKeyedLockProvider lockProvider)
    {
        _lockProvider = lockProvider ?? throw new ArgumentNullException(nameof(lockProvider));
    }

    public async ValueTask<RateLimitResult> ConsumeAsync(
        string key,
        int limit,
        TimeSpan window,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var lockKey = $"ratelimit:{key}";
        await using var lease = await _lockProvider.AcquireAsync(lockKey, ct);

        var now = DateTimeOffset.UtcNow;

        if (_states.TryGetValue(key, out var state))
        {
            var elapsed = now - state.WindowStart;
            if (elapsed < window)
            {
                if (state.Count >= limit)
                {
                    var resetAt = state.WindowStart + window;
                    var retryAfter = resetAt - now;
                    if (retryAfter < TimeSpan.Zero)
                    {
                        retryAfter = TimeSpan.Zero;
                    }

                    return new RateLimitResult(
                        Allowed: false,
                        Limit: limit,
                        Remaining: 0,
                        RetryAfter: retryAfter,
                        ResetAt: resetAt,
                        Reason: "Rate limit exceeded");
                }

                state.Count++;
                var remaining = limit - state.Count;
                var currentResetAt = state.WindowStart + window;

                return new RateLimitResult(
                    Allowed: true,
                    Limit: limit,
                    Remaining: remaining,
                    RetryAfter: null,
                    ResetAt: currentResetAt,
                    Reason: null);
            }
        }

        // Window expired or miss -> lazy reset
        var newState = new WindowState
        {
            WindowStart = now,
            Count = 1
        };
        _states[key] = newState;

        var newResetAt = now + window;
        return new RateLimitResult(
            Allowed: true,
            Limit: limit,
            Remaining: limit - 1,
            RetryAfter: null,
            ResetAt: newResetAt,
            Reason: null);
    }
}
