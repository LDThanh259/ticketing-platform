using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class BookingShowTrendingScoreReaderTests
{
    [Fact]
    public async Task GetScores_WeightsTicketsByOrderAge_AndSkipsNonPaidAndFutureOrders()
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

        var asOf = new DateTime(2026, 8, 20, 12, 0, 0, DateTimeKind.Utc);
        var showId = Guid.NewGuid();
        var otherShowId = Guid.NewGuid();

        var holdsByShow = new Dictionary<Guid, List<Hold>>();
        Hold NewHold(Guid forShow)
        {
            var hold = CreateHold(forShow);
            if (!holdsByShow.TryGetValue(forShow, out var list))
            {
                holdsByShow[forShow] = list = [];
            }
            list.Add(hold);
            return hold;
        }

        // Show chính — đơn hôm nay (tuổi 0): 3 vé × 1 = 3; 1 ngày trước: 2 × 0,5 = 1;
        // 7 ngày trước: 8 × 1/128 = 0,0625. Tổng = 4,0625.
        var today = NewHold(showId);
        var yesterday = NewHold(showId);
        var weekAgo = NewHold(showId);
        var pending = NewHold(showId);
        var future = NewHold(showId);
        // Show khác — 1 vé refunded (vẫn tính, đã từng thu tiền) + 5 vé paid = 6.
        var otherRefunded = NewHold(otherShowId);
        var otherPaid = NewHold(otherShowId);

        db.Holds.AddRange(today, yesterday, weekAgo, pending, future, otherRefunded, otherPaid);
        var orders = new[]
        {
            CreateOrder(today.Id, OrderStatus.Paid, asOf, feePolicyId),
            CreateOrder(yesterday.Id, OrderStatus.Paid, asOf.AddDays(-1), feePolicyId),
            CreateOrder(weekAgo.Id, OrderStatus.Paid, asOf.AddDays(-7), feePolicyId),
            CreateOrder(pending.Id, OrderStatus.PendingPayment, asOf, feePolicyId),
            CreateOrder(future.Id, OrderStatus.Paid, asOf.AddDays(1), feePolicyId),
            CreateOrder(otherRefunded.Id, OrderStatus.Refunded, asOf, feePolicyId),
            CreateOrder(otherPaid.Id, OrderStatus.Paid, asOf, feePolicyId),
        };
        db.Orders.AddRange(orders);
        db.OrderItems.AddRange(
            CreateItem(orders[0].Id, 3),
            CreateItem(orders[1].Id, 2),
            CreateItem(orders[2].Id, 8),
            CreateItem(orders[3].Id, 100),
            CreateItem(orders[4].Id, 100),
            CreateItem(orders[5].Id, 1),
            CreateItem(orders[6].Id, 5));
        await db.SaveChangesAsync();

        var reader = new BookingShowTrendingScoreReader(db);
        var scores = await reader.GetScoresAsync([showId, otherShowId], asOf);

        Assert.Equal(4.0625, scores[showId], precision: 10);
        Assert.Equal(6d, scores[otherShowId], precision: 10);
    }

    [Fact]
    public async Task GetScores_EmptyShowList_ReturnsEmptyWithoutQuerying()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new BookingDbContext(options);

        var reader = new BookingShowTrendingScoreReader(db);
        var scores = await reader.GetScoresAsync([], DateTime.UtcNow);

        Assert.Empty(scores);
    }

    private static Hold CreateHold(Guid showId) => new()
    {
        Id = Guid.NewGuid(),
        ShowId = showId,
        ActorId = Guid.NewGuid(),
        Status = HoldStatus.Converted,
        ExpiresAt = DateTime.UtcNow.AddHours(1),
        CreatedAt = DateTime.UtcNow
    };

    private static Order CreateOrder(Guid holdId, OrderStatus status, DateTime? paidAt, Guid feePolicyId) => new()
    {
        Id = Guid.NewGuid(),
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

    private static OrderItem CreateItem(Guid orderId, int quantity) => new()
    {
        Id = Guid.NewGuid(),
        OrderId = orderId,
        TicketTypeId = Guid.NewGuid(),
        Quantity = quantity,
        UnitPriceMinor = 100
    };
}
