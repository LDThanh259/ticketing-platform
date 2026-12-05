using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// Implementation của <see cref="IOrderSeatAllocationReader"/> đọc từ BookingDbContext.
/// Scoped và dùng CHUNG instance DbContext mà DI đã cấp cho các handler trong scope, nên
/// TicketIssuer vẫn đọc được trong transaction phát hành mà không mở kết nối thứ hai.
/// </summary>
public sealed class OrderSeatAllocationReader(BookingDbContext db) : IOrderSeatAllocationReader
{
    public async Task<IReadOnlyList<OrderSeatAllocationSnapshot>> GetByOrderAsync(
        Guid orderId, CancellationToken cancellationToken = default) =>
        await (from a in db.OrderItemSeatAllocations.AsNoTracking()
               join i in db.OrderItems.AsNoTracking() on a.OrderItemId equals i.Id
               where i.OrderId == orderId
               orderby a.OrderItemId, a.TicketOrdinal
               select new OrderSeatAllocationSnapshot(
                   a.OrderItemId, a.TicketOrdinal, a.InventoryUnitId, a.SeatLabel, a.SectionId, a.ShowId, a.MapVersionId))
            .ToListAsync(cancellationToken);

}
