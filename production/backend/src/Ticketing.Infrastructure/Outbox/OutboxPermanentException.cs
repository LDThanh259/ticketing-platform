namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// A payload cannot succeed under the current outbox contract and must be
/// quarantined for manual review instead of retried indefinitely.
/// </summary>
public sealed class OutboxPermanentException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);
