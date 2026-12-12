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
        var order = new Order { Id = Guid.NewGuid(), ActorId = actor, Hold = new Hold { Id = Guid.NewGuid(), ActorId = actor, ShowId = Guid.NewGuid() }, Status = OrderStatus.PendingPayment,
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
    [Fact]
    public async Task OrderContext_UsesDurableSnapshotsAndLegacyHoldShowId()
    {
        await using var db = NewDb();
        var actor = Guid.NewGuid();
        var hold = new Hold { Id = Guid.NewGuid(), ActorId = actor, ShowId = Guid.NewGuid() };
        var order = new Order { Id = Guid.NewGuid(), ActorId = actor, Hold = hold, FeeBearer = "Organizer",
            EventId = Guid.NewGuid(), ShowId = hold.ShowId, ShowEndAt = DateTime.UtcNow.AddHours(3) };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        var queries = new BookingQueries(db);
        var detail = await queries.GetOrderAsync(order.Id, actor, default);
        var listed = Assert.Single((await queries.ListOrdersAsync(actor, 1, 20, default)).Items);
        foreach (var view in new[] { detail!, listed })
        {
            Assert.Equal(order.EventId, view.EventId);
            Assert.Equal(hold.ShowId, view.ShowId);
            Assert.Equal(order.ShowEndAt, view.ShowEndAt);
        }
        order.EventId = null; order.ShowId = null; order.ShowEndAt = null;
        await db.SaveChangesAsync();
        var legacy = await queries.GetOrderAsync(order.Id, actor, default);
        Assert.Equal(hold.ShowId, legacy!.ShowId);
        Assert.Null(legacy.EventId);
        Assert.Null(legacy.ShowEndAt);
        Assert.Equal(hold.ShowId, Assert.Single((await queries.ListOrdersAsync(actor, 1, 20, default)).Items).ShowId);
    }

    [Theory]
    [InlineData(OrderStatus.PendingPayment)]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Expired)]
    public async Task CheckoutContact_IsOwnerScopedAndExcludedFromOrderViews(OrderStatus status)
    {
        await using var db = NewDb();
        var order = new Order { Id = Guid.NewGuid(), Hold = new Hold { Id = Guid.NewGuid(), ShowId = Guid.NewGuid() }, ActorId = Guid.NewGuid(), FeeBearer = "Organizer",
            Status = status, BuyerFullName = "Buyer", BuyerEmail = "buyer@example.test", BuyerPhone = "0901234567" };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        var queries = new BookingQueries(db);
        var contact = await queries.GetOrderCheckoutAsync(order.Id, order.ActorId, default);
        Assert.Equal("buyer@example.test", contact!.BuyerEmail);
        Assert.Null(await queries.GetOrderCheckoutAsync(order.Id, Guid.NewGuid(), default));
        Assert.Null(await queries.GetOrderCheckoutAsync(Guid.NewGuid(), order.ActorId, default));
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var detail = System.Text.Json.JsonSerializer.Serialize(await queries.GetOrderAsync(order.Id, order.ActorId, default), options);
        var list = System.Text.Json.JsonSerializer.Serialize(await queries.ListOrdersAsync(order.ActorId, 1, 20, default), options);
        foreach (var json in new[] { detail, list })
            foreach (var field in new[] { "buyerEmail", "buyerFullName", "buyerPhone", "termsVersion" })
                Assert.DoesNotContain(field, json);
        var receipt = await queries.GetPaidOrderReceiptAsync(order.Id, order.ActorId, default);
        Assert.Equal(status == OrderStatus.Paid, receipt is not null);
    }

}
