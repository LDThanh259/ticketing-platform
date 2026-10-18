using Ticketing.Booking.Domain;

namespace Ticketing.Booking.Application.Queries;

public sealed record BookingTicketOrderItemSnapshot(Guid Id, int Quantity);

public sealed record BookingTicketOrderDetails(
    Guid OrderId, OrderStatus Status, DateTime? PaidAt,
    string? EventName, DateTime? ShowStartAt, string? VenueName);

public sealed record BookingTicketOrderSnapshot(
    Guid OrderId,
    Guid ActorId,
    OrderStatus Status,
    DateTime? PaidAt,
    Guid? ShowId,
    string? EventName,
    DateTime? ShowStartAt,
    string? VenueName,
    IReadOnlyList<BookingTicketOrderItemSnapshot> Items);

/// <summary>Ticketing locks Booking-owned orders through this transaction-aware contract.</summary>
public interface IOrderTicketingReader
{
    /// <summary>Locks the order row before returning its ticketing snapshot; missing orders return null.</summary>
    Task<BookingTicketOrderSnapshot?> LockForTicketingAsync(
        Guid orderId, CancellationToken cancellationToken = default);
}
