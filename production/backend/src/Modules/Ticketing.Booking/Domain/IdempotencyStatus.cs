namespace Ticketing.Booking.Domain;

/// <summary>
/// Trạng thái của một IdempotencyRecord.
/// </summary>
public enum IdempotencyStatus
{
    Processing = 0,
    Completed = 1,
    FailedRetryable = 2
}
