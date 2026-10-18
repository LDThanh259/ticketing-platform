using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Services;

public sealed class BookingTicketDataReader(BookingDbContext db) : IBookingTicketDataReader
{
    public async Task<IReadOnlyDictionary<Guid, BookingTicketOrderDetails>> GetDetailsByOrderItemIdsAsync(
        IReadOnlyCollection<Guid> orderItemIds, CancellationToken cancellationToken = default)
    {
        var ids = orderItemIds.Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<Guid, BookingTicketOrderDetails>();

        var rows = await (from item in db.OrderItems.AsNoTracking()
                          join order in db.Orders.AsNoTracking() on item.OrderId equals order.Id
                          where ids.Contains(item.Id)
                          select new
                          {
                              OrderItemId = item.Id,
                              order.Id,
                              order.EventName,
                              order.ShowStartAt,
                              order.VenueName
                          })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.OrderItemId, row => new BookingTicketOrderDetails(
            row.Id, row.EventName, row.ShowStartAt, row.VenueName));
    }

    public async Task<IReadOnlyList<Guid>> GetOrderItemIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default) =>
        await db.OrderItems.AsNoTracking()
            .Where(item => item.OrderId == orderId)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
}
