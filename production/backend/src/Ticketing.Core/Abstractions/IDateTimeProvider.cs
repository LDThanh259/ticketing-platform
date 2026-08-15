namespace Ticketing.Core.Abstractions;

/// <summary>
/// Abstraction for system time operations.
/// Allows easy unit test mocking across all modules.
/// </summary>
public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
    DateTimeOffset UtcNowOffset { get; }
}
