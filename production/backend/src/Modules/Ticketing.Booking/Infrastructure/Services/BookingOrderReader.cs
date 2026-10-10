using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Booking.Infrastructure.Services;

/// <summary>
/// Trả lời "đọc order để dựng thông báo" cho Notification — xem
/// <see cref="IBookingOrderReader"/>.
///
/// <para>Booking là module DUY NHẤT biết order → show: <c>Order</c> không cột ShowId hay
/// EventId, phải đi qua <c>Hold</c> (<c>orders.hold_id → holds.show_id</c>).</para>
///
/// <para>Tên hạng vé không được snapshot trên order, nên đọc qua contract
/// <see cref="ICatalogTicketTypeReader"/> thay vì JOIN thẳng bảng Catalog.</para>
///
/// <para>Đây là nguồn dữ liệu DUY NHẤT cho nội dung thông báo booking — không đọc từ
/// payload outbox và không tin request của client.</para>
/// </summary>
public sealed class BookingOrderReader(
    BookingDbContext db,
    ICatalogTicketTypeReader catalogTicketTypes) : IBookingOrderReader
{
    public async Task<BookingOrderNotificationDto?> GetForNotificationAsync(
        Guid orderId, CancellationToken cancellationToken = default)
    {
        var row = await (
            from order in db.Orders.AsNoTracking()
            join hold in db.Holds.AsNoTracking() on order.HoldId equals hold.Id
            where order.Id == orderId
            select new
            {
                order.Id,
                order.ActorId,
                order.AmountMinor,
                order.Currency,
                hold.ShowId,
                order.BuyerEmail,
                order.EventName,
                order.ShowStartAt,
                order.VenueName,
                order.VenueAddress
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var items = await db.OrderItems
            .AsNoTracking()
            .Where(i => i.OrderId == row.Id)
            .Select(i => new { i.Id, i.TicketTypeId, i.TicketTypeName, i.Quantity })
            .ToListAsync(cancellationToken);

        var missingTypeIds = items.Where(i => string.IsNullOrWhiteSpace(i.TicketTypeName))
            .Select(i => i.TicketTypeId).Distinct().ToArray();
        var ticketTypes = await catalogTicketTypes.GetBatchByIdsAsync(missingTypeIds, cancellationToken);

        var lines = items
            .OrderBy(i => i.TicketTypeId)
            .Select(i => new BookingOrderLineDto(
                i.Id,
                i.TicketTypeId,
                !string.IsNullOrWhiteSpace(i.TicketTypeName)
                    ? i.TicketTypeName
                    : ticketTypes.TryGetValue(i.TicketTypeId, out var t) ? t.Name : string.Empty,
                i.Quantity))
            .ToList();

        return new BookingOrderNotificationDto(
            row.Id,
            row.ActorId,
            row.AmountMinor,
            row.Currency,
            row.ShowId,
            lines,
            row.BuyerEmail,
            row.EventName,
            row.ShowStartAt,
            row.VenueName,
            row.VenueAddress);
    }

    public async Task<IReadOnlyList<Guid>> ListNotifiableOrderIdsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken cancellationToken = default)
    {
        if (showIds.Count == 0) return [];

        return await db.Orders.AsNoTracking()
            .Where(order => (order.Status == OrderStatus.Paid
                    || order.Status == OrderStatus.RefundPending
                    || order.Status == OrderStatus.Refunded
                    || order.Status == OrderStatus.LateSuccessRefundPending
                    || order.Status == OrderStatus.PendingPayment)
                && order.Hold != null && showIds.Contains(order.Hold.ShowId))
            .OrderBy(order => order.Id)
            .Select(order => order.Id)
            .ToListAsync(cancellationToken);
    }
}
