using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Xunit;

public sealed class BookingCheckoutQueryTests
{
    private static BookingDbContext NewDb() => new(new DbContextOptionsBuilder<BookingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task OrderReadAndList_ReturnStableLineIdsAndSeatsInTicketOrdinalOrder()
    {
        await using var db = NewDb();
        var actor = Guid.NewGuid();
        var line = new OrderItem { Id = Guid.NewGuid(), TicketTypeId = Guid.NewGuid(), TicketTypeName = "VIP", Quantity = 2 };
        line.SeatAllocations.Add(new() { Id = Guid.NewGuid(), TicketOrdinal = 2, InventoryUnitId = Guid.NewGuid(), SeatLabel = "A-12" });
        line.SeatAllocations.Add(new() { Id = Guid.NewGuid(), TicketOrdinal = 1, InventoryUnitId = Guid.NewGuid(), SeatLabel = "A-11" });
        var ga = new OrderItem { Id = Guid.NewGuid(), TicketTypeId = Guid.NewGuid(), Quantity = 1 };
        var order = new Order { Id = Guid.NewGuid(), ActorId = actor, Status = OrderStatus.PendingPayment,
            FeeBearer = "Organizer", ExpiresAt = DateTime.UtcNow.AddMinutes(15), Items = [line, ga] };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var queries = new BookingQueries(db);
        var detail = await queries.GetOrderAsync(order.Id, actor, default);
        var list = await queries.ListOrdersAsync(actor, 1, 20, default);
        foreach (var view in new[] { detail!, Assert.Single(list.Items) })
        {
            var reserved = Assert.Single(view.Items, i => i.OrderItemId == line.Id);
            Assert.Equal(new[] { "A-11", "A-12" }, reserved.Seats!.Select(s => s.SeatLabel));
            Assert.Equal(new[] { 1, 2 }, reserved.Seats!.Select(s => s.TicketOrdinal));
            Assert.Empty(Assert.Single(view.Items, i => i.OrderItemId == ga.Id).Seats!);
        }
        Assert.Null(await queries.GetOrderAsync(order.Id, Guid.NewGuid(), default));
        Assert.Empty((await queries.ListOrdersAsync(Guid.NewGuid(), 1, 20, default)).Items);
    }
}
