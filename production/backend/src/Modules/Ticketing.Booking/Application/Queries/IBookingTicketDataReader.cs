namespace Ticketing.Booking.Application.Queries;

/// <summary>Reads Booking-owned ticket metadata without requiring a cross-module transaction.</summary>
public interface IBookingTicketDataReader
{
    /// <summary>Display metadata for ticket list rows, keyed by Booking-owned order item id.</summary>
    Task<IReadOnlyDictionary<Guid, BookingTicketOrderDetails>> GetDetailsByOrderItemIdsAsync(
        IReadOnlyCollection<Guid> orderItemIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetOrderItemIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default);
}
