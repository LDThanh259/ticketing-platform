using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

public sealed class OrderAcceptedTicketLookup(
    BookingDbContext booking,
    TicketingDbContext ticketing,
    IAcceptedTicketLookup acceptedTickets) : IOrderAcceptedTicketLookup
{
    public async Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default)
    {
        var orderItemIds = await booking.OrderItems.AsNoTracking()
            .Where(item => item.OrderId == orderId)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);
        if (orderItemIds.Length == 0) return new HashSet<Guid>();

        var ticketIds = await ticketing.Tickets.AsNoTracking()
            .Where(ticket => orderItemIds.Contains(ticket.OrderItemId))
            .Select(ticket => ticket.Id)
            .ToArrayAsync(cancellationToken);

        return await acceptedTickets.GetAcceptedTicketIdsAsync(ticketIds, cancellationToken);
    }
}
