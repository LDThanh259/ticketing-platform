using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Services;

public sealed class OrderTicketingReader(BookingDbContext db, ICrossModuleUnitOfWork uow)
    : IOrderTicketingReader
{
    public async Task<BookingTicketOrderSnapshot?> LockForTicketingAsync(
        Guid orderId, CancellationToken cancellationToken = default)
    {
        if (uow.Transaction is null)
            throw new InvalidOperationException("Ticketing order reads require an active caller transaction.");
        if (db.Database.CurrentTransaction is null)
            uow.Enlist(db);

        var connection = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using (var command = new NpgsqlCommand(
            "SELECT \"Id\" FROM \"orders\" WHERE \"Id\" = @id FOR UPDATE", connection, uow.Transaction))
        {
            command.Parameters.AddWithValue("id", orderId);
            await command.ExecuteScalarAsync(cancellationToken);
        }

        var order = await db.Orders.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Hold)
            .SingleOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        return order is null
            ? null
            : new BookingTicketOrderSnapshot(
                order.Id,
                order.ActorId,
                order.Status,
                order.PaidAt,
                order.Hold?.ShowId,
                order.EventName,
                order.ShowStartAt,
                order.VenueName,
                order.Items.Select(item => new BookingTicketOrderItemSnapshot(item.Id, item.Quantity)).ToArray());
    }
}
