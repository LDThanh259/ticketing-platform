using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

public sealed class OrderAcceptedTicketLookup(
    IBookingTicketDataReader orders,
    TicketingDbContext ticketing,
    IAcceptedTicketLookup acceptedTickets) : IOrderAcceptedTicketLookup
{
    public async Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default)
    {
        var orderItemIds = await orders.GetOrderItemIdsAsync(orderId, cancellationToken);
        if (orderItemIds.Count == 0) return new HashSet<Guid>();

        var ticketIds = await ticketing.Tickets.AsNoTracking()
            .Where(ticket => orderItemIds.Contains(ticket.OrderItemId))
            .Select(ticket => ticket.Id)
            .ToArrayAsync(cancellationToken);

        return await acceptedTickets.GetAcceptedTicketIdsAsync(ticketIds, cancellationToken);
    }
}
