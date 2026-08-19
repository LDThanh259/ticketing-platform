namespace Ticketing.Infrastructure.RateLimiting;

public interface IFixedWindowRateLimiter
{
    ValueTask<RateLimitResult> ConsumeAsync(
        string key,
        int limit,
        TimeSpan window,
        CancellationToken ct = default);
}
