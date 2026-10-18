using Ticketing.Booking.Domain;

namespace Ticketing.Booking.Application.PaymentSettlement;

public sealed record BookingPaymentOrderSnapshot(
    Guid OrderId,
    Guid HoldId,
    Guid ActorId,
    OrderStatus Status,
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
    PayoutStatus? PayoutStatus,
    string? RefundFeeRulesJson);

/// <summary>
/// Booking-owned reads and state changes used by Payment settlement. Each method joins the
/// caller's scoped transaction; Booking keeps its context and row locks private.
/// </summary>
public interface IBookingPaymentState
{
    Task<BookingPaymentOrderSnapshot?> LockOrderForPaymentAsync(Guid orderId, CancellationToken ct);
    Task<BookingPaymentHoldSnapshot> LockHoldForPaymentAsync(Guid holdId, CancellationToken ct);
    Task MarkPaidAsync(Guid orderId, Guid holdId, DateTime paidAt, CancellationToken ct);
    Task MarkLateSuccessRefundPendingAsync(Guid orderId, CancellationToken ct);
    Task<BookingRefundOrderSnapshot> LockOrderForRefundAsync(Guid orderId, CancellationToken ct);
    Task ApplyRefundAsync(
        Guid orderId,
        OrderStatus status,
        long? platformFeeRefundedMinor,
        long? organizerPayableMinor,
        CancellationToken ct);
}
