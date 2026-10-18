using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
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
                              order.Status,
                              order.PaidAt,
                              order.EventName,
                              order.ShowStartAt,
                              order.VenueName
                          })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.OrderItemId, row => new BookingTicketOrderDetails(
            row.Id, row.Status, row.PaidAt, row.EventName, row.ShowStartAt, row.VenueName));
    }

    public async Task<IReadOnlyList<BookingOrderTicketSnapshot>> GetOrderTicketReconciliationBatchAsync(
        Guid? afterOrderId, DateTime recentPaidAtSince, int batchSize,
        CancellationToken cancellationToken = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(order => (order.Status == OrderStatus.Paid
                    || (order.PaidAt != null && order.PaidAt >= recentPaidAtSince))
                && (afterOrderId == null || order.Id.CompareTo(afterOrderId.Value) > 0))
            .OrderBy(order => order.Id)
            .Take(Math.Clamp(batchSize, 1, 500))
            .Select(order => new { order.Id, order.Status, order.PaidAt })
            .ToListAsync(cancellationToken);
        if (orders.Count == 0) return [];

        var orderIds = orders.Select(order => order.Id).ToArray();
        var items = await db.OrderItems.AsNoTracking()
            .Where(item => orderIds.Contains(item.OrderId))
            .Select(item => new { item.OrderId, item.Id, item.Quantity })
            .ToListAsync(cancellationToken);
        var itemsByOrder = items.GroupBy(item => item.OrderId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<BookingTicketOrderItemSnapshot>)group
                    .Select(item => new BookingTicketOrderItemSnapshot(item.Id, item.Quantity))
                    .ToArray());

        return orders.Select(order => new BookingOrderTicketSnapshot(
            order.Id, order.Status, order.PaidAt, itemsByOrder.GetValueOrDefault(order.Id, []))).ToArray();
    }

    public async Task<IReadOnlyList<Guid>> GetOrderItemIdsAsync(
        Guid orderId, CancellationToken cancellationToken = default) =>
        await db.OrderItems.AsNoTracking()
            .Where(item => item.OrderId == orderId)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
}
