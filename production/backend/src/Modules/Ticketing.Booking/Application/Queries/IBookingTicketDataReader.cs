namespace Ticketing.Booking.Application.Queries;

using Ticketing.Booking.Domain;

/// <summary>Reads Booking-owned ticket metadata without requiring a cross-module transaction.</summary>
public interface IBookingTicketDataReader
{
    /// <summary>Display metadata for ticket list rows, keyed by Booking-owned order item id.</summary>
    Task<IReadOnlyDictionary<Guid, BookingTicketOrderDetails>> GetDetailsByOrderItemIdsAsync(
        IReadOnlyCollection<Guid> orderItemIds, CancellationToken cancellationToken = default);

    /// <summary>Orders relevant to ticket reconciliation, paged by order id.</summary>
    Task<IReadOnlyList<BookingOrderTicketSnapshot>> GetOrderTicketReconciliationBatchAsync(
        Guid? afterOrderId, DateTime recentPaidAtSince, int batchSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> GetOrderItemIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default);
}

public sealed record BookingOrderTicketSnapshot(
    Guid OrderId, OrderStatus Status, DateTime? PaidAt,
    IReadOnlyList<BookingTicketOrderItemSnapshot> Items);
