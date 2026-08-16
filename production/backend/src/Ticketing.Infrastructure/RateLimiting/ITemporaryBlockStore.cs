namespace Ticketing.Infrastructure.RateLimiting;

public interface ITemporaryBlockStore
{
    ValueTask<bool> IsBlockedAsync(string key, CancellationToken ct = default);

    ValueTask BlockAsync(
        string key,
        TimeSpan duration,
        CancellationToken ct = default);

    ValueTask ResetAsync(string key, CancellationToken ct = default);
}
