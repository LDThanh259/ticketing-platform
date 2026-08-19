namespace Ticketing.Infrastructure.RateLimiting;

public sealed record RateLimitResult(
    bool Allowed,
    int Limit,
    int Remaining,
    TimeSpan? RetryAfter,
    DateTimeOffset ResetAt,
    string? Reason);
