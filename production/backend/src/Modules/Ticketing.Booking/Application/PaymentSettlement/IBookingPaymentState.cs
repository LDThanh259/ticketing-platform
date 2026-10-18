namespace Ticketing.Booking.Application.PaymentSettlement;

public sealed record BookingPaymentAttemptSnapshot(
    bool IsPendingPayment,
    DateTime ExpiresAt,
    long BuyerTotalMinor,
    string Currency);

public sealed record BookingPaymentOrderSnapshot(
    Guid OrderId,
    Guid HoldId,
    Guid ActorId,
    bool IsPendingPayment,
    DateTime ExpiresAt,
    long BuyerTotalMinor,
    string Currency,
    Guid ShowId);

public sealed record BookingPaymentHoldSnapshot(
    Guid ActorId,
    IReadOnlyList<BookingPaymentHoldItem> Items);

public sealed record BookingPaymentHoldItem(Guid? InventoryUnitId, Guid? BucketId, int Quantity);

public sealed record BookingRefundOrderSnapshot(
    long BuyerTotalMinor,
    long TicketSubtotalMinor,
    long PlatformFeeMinor,
    bool IsPayoutConfirmed,
    bool HasPayoutStatus,
    string? RefundFeeRulesJson);

public sealed record BookingRefundProtectionSnapshot(bool IsPayoutConfirmed);

public sealed record BookingRefundRequestSnapshot(bool IsPaid, bool IsPayoutConfirmed);

/// <summary>
/// Booking-owned reads and state changes used by Payment. Lock and mutation methods join the
/// caller's scoped transaction; Booking keeps its context and row locks private.
/// </summary>
public interface IBookingPaymentState
{
    Task<BookingPaymentAttemptSnapshot?> GetPaymentAttemptSnapshotAsync(
        Guid orderId, Guid actorId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetPaidOrderIdsByShowIdsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken ct);
    Task<BookingRefundProtectionSnapshot?> GetRefundProtectionAsync(Guid orderId, CancellationToken ct);
    Task<BookingPaymentOrderSnapshot?> LockOrderForPaymentAsync(Guid orderId, CancellationToken ct);
    Task<BookingPaymentHoldSnapshot> LockHoldForPaymentAsync(Guid holdId, CancellationToken ct);
    Task<BookingRefundRequestSnapshot?> LockOrderForRefundRequestAsync(Guid orderId, CancellationToken ct);
    Task<bool> TryMarkRefundPendingAsync(Guid orderId, CancellationToken ct);
    Task MarkPaidAsync(Guid orderId, Guid holdId, DateTime paidAt, CancellationToken ct);
    Task MarkLateSuccessRefundPendingAsync(Guid orderId, CancellationToken ct);
    Task<BookingRefundOrderSnapshot> LockOrderForRefundAsync(Guid orderId, CancellationToken ct);
    Task ApplyRefundAsync(
        Guid orderId,
        bool anotherPaidAttemptRemains,
        long? platformFeeRefundedMinor,
        long? organizerPayableMinor,
        CancellationToken ct);
}
