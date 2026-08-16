namespace Ticketing.Infrastructure.Caching;

public sealed record CacheEntryOptions
{
    public TimeSpan? AbsoluteExpirationRelativeToNow { get; init; }
    public TimeSpan? SlidingExpiration { get; init; }
    public long? Size { get; init; }
    public IReadOnlyCollection<string>? Tags { get; init; }
}
