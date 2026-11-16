using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class BookingTicketDataReaderTests
{
    [Fact]
    public async Task PaidOrderTicketBatch_PagesOrdersWithTheirItemQuantities()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new BookingDbContext(options);

        var feePolicyId = Guid.NewGuid();
        db.FeePolicies.Add(new FeePolicy
        {
            Id = feePolicyId,
            Status = FeePolicyStatus.Retired,
            EffectiveFrom = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            CurrencyCodesJson = "[]"
        });
        var paidAt = DateTime.UtcNow.AddMinutes(-10);
        var paidOrders = new[]
        {
            CreateOrder(Guid.Parse("00000000-0000-0000-0000-000000000001"), OrderStatus.Paid, paidAt, feePolicyId),
            CreateOrder(Guid.Parse("00000000-0000-0000-0000-000000000002"), OrderStatus.Paid, paidAt, feePolicyId)
        };
        var pendingOrder = CreateOrder(Guid.Parse("00000000-0000-0000-0000-000000000003"),
            OrderStatus.PendingPayment, null, feePolicyId);
        var refundedOrder = CreateOrder(Guid.Parse("00000000-0000-0000-0000-000000000004"),
            OrderStatus.Refunded, paidAt, feePolicyId);
        db.Holds.AddRange(paidOrders.Select(order => CreateHold(order.HoldId, order.ActorId))
            .Append(CreateHold(pendingOrder.HoldId, pendingOrder.ActorId))
            .Append(CreateHold(refundedOrder.HoldId, refundedOrder.ActorId)));
        db.Orders.AddRange(paidOrders.Append(pendingOrder).Append(refundedOrder));
        var itemIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        db.OrderItems.AddRange(
            CreateItem(itemIds[0], paidOrders[0].Id, 2),
            CreateItem(itemIds[1], paidOrders[0].Id, 1),
            CreateItem(itemIds[2], paidOrders[1].Id, 4),
            CreateItem(itemIds[3], pendingOrder.Id, 5),
            CreateItem(itemIds[4], refundedOrder.Id, 1));
        await db.SaveChangesAsync();

        var reader = new BookingTicketDataReader(db);
        var recentPaidAtSince = DateTime.UtcNow.AddHours(-24);
        var first = await reader.GetOrderTicketReconciliationBatchAsync(null, recentPaidAtSince, 1);
        var second = await reader.GetOrderTicketReconciliationBatchAsync(first[0].OrderId, recentPaidAtSince, 1);
        var third = await reader.GetOrderTicketReconciliationBatchAsync(second[0].OrderId, recentPaidAtSince, 1);
        var end = await reader.GetOrderTicketReconciliationBatchAsync(third[0].OrderId, recentPaidAtSince, 1);
        var details = await reader.GetDetailsByOrderItemIdsAsync([itemIds[0], itemIds[3]]);

        Assert.Equal(paidOrders[0].Id, Assert.Single(first).OrderId);
        Assert.Equal(paidOrders[1].Id, Assert.Single(second).OrderId);
        Assert.Equal(refundedOrder.Id, Assert.Single(third).OrderId);
        Assert.Equal(OrderStatus.Refunded, third[0].Status);
        Assert.Empty(end);
        Assert.Equal(new[] { 1, 2 }, first[0].Items.Select(item => item.Quantity).OrderBy(quantity => quantity).ToArray());
        Assert.Equal(OrderStatus.Paid, details[itemIds[0]].Status);
        Assert.Equal(paidAt, details[itemIds[0]].PaidAt);
        Assert.Equal(OrderStatus.PendingPayment, details[itemIds[3]].Status);
    }

    private static Order CreateOrder(Guid id, OrderStatus status, DateTime? paidAt, Guid feePolicyId)
    {
        var holdId = Guid.NewGuid();
        return new Order
        {
            Id = id,
            HoldId = holdId,
            ActorId = Guid.NewGuid(),
            Status = status,
            AmountMinor = 100,
            Currency = "VND",
            TicketSubtotalMinor = 100,
            BuyerTotalMinor = 100,
            FeeBearer = nameof(FeeBearer.Organizer),
            FeePolicyId = feePolicyId,
            ExpiresAt = DateTime.UtcNow.AddHours(1),
            PaidAt = paidAt,
            CreatedAt = DateTime.UtcNow
        };
    }

    private static Hold CreateHold(Guid id, Guid actorId) => new()
    {
        Id = id,
        ShowId = Guid.NewGuid(),
        ActorId = actorId,
        Status = HoldStatus.Converted,
        ExpiresAt = DateTime.UtcNow.AddHours(1),
        CreatedAt = DateTime.UtcNow
    };

    private static OrderItem CreateItem(Guid id, Guid orderId, int quantity) => new()
    {
        Id = id,
        OrderId = orderId,
        TicketTypeId = Guid.NewGuid(),
        Quantity = quantity,
        UnitPriceMinor = 100
    };
}
