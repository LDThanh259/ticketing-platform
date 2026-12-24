using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Api;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Application;
using Xunit;

public sealed class PendingCheckoutQueryTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly Guid ShowId = Guid.NewGuid();
    private static readonly Guid EventId = Guid.NewGuid();
    private static readonly Guid VipType = Guid.NewGuid();
    private static readonly Guid GaType = Guid.NewGuid();
    private static readonly Guid SeatA = Guid.NewGuid();
    private static readonly Guid SeatB = Guid.NewGuid();
    private static readonly Guid Bucket = Guid.NewGuid();

    private static BookingDbContext NewDb() => new(new DbContextOptionsBuilder<BookingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PendingCheckoutQueries Queries(BookingDbContext db) => new(db, new Catalog(), new Inventory());

    private static Hold NewHold(HoldStatus status, DateTime expiresAt, Guid? actor = null) => new()
    {
        Id = Guid.NewGuid(), ActorId = actor ?? Actor, ShowId = ShowId, Status = status,
        ExpiresAt = expiresAt, CreatedAt = expiresAt.AddMinutes(-15)
    };

    private static Order NewOrder(Hold hold, OrderStatus status) => new()
    {
        Id = Guid.NewGuid(), ActorId = hold.ActorId, Hold = hold, HoldId = hold.Id, Status = status,
        ExpiresAt = hold.ExpiresAt, CreatedAt = hold.CreatedAt, FeeBearer = "Buyer", Currency = "VND",
        BuyerTotalMinor = 2_572_800, EventId = EventId, ShowId = ShowId, EventName = "Đêm nhạc mùa đông",
        BuyerEmail = "buyer@example.test",
        Items = [new OrderItem { Id = Guid.NewGuid(), TicketTypeId = VipType, TicketTypeName = "VIP", Quantity = 1, UnitPriceMinor = 1_200_000 }]
    };

    [Fact]
    public async Task List_ReturnsMissingStepForHoldsAndPendingOrders_OwnerScoped()
    {
        await using var db = NewDb();
        var now = DateTime.UtcNow;
        var paymentHold = NewHold(HoldStatus.Active, now.AddMinutes(9));
        db.Orders.Add(NewOrder(paymentHold, OrderStatus.PendingPayment));
        var infoHold = NewHold(HoldStatus.Active, now.AddMinutes(3));
        infoHold.Items.Add(new HoldItem { Id = Guid.NewGuid(), InventoryUnitId = SeatB, Quantity = 1, SelectionOrdinal = 2 });
        infoHold.Items.Add(new HoldItem { Id = Guid.NewGuid(), InventoryUnitId = SeatA, Quantity = 1, SelectionOrdinal = 1 });
        infoHold.Items.Add(new HoldItem { Id = Guid.NewGuid(), BucketId = Bucket, Quantity = 3 });
        db.Holds.Add(infoHold);
        // Không thuộc "đang chờ": đơn đã trả, hold của người khác.
        db.Orders.Add(NewOrder(NewHold(HoldStatus.Converted, now.AddMinutes(5)), OrderStatus.Paid));
        db.Holds.Add(NewHold(HoldStatus.Active, now.AddMinutes(5), Guid.NewGuid()));
        db.Orders.Add(NewOrder(NewHold(HoldStatus.Active, now.AddMinutes(5), Guid.NewGuid()), OrderStatus.PendingPayment));
        await db.SaveChangesAsync();

        var result = await Queries(db).ListAsync(Actor, default);

        Assert.Equal(2, result.Items.Count);
        // Sắp theo hạn gần nhất trước: hold 3 phút đứng trên đơn 9 phút.
        var info = result.Items[0];
        Assert.Equal(infoHold.Id, info.HoldId);
        Assert.Null(info.OrderId);
        Assert.Equal(PendingCheckoutStage.BuyerInfo, info.Stage);
        Assert.Equal(PendingCheckoutState.Active, info.Status);
        Assert.Equal(EventId, info.EventId);
        Assert.Equal(ShowId, info.ShowId);
        Assert.Equal("Đêm nhạc mùa đông", info.EventName);
        Assert.True(info.AmountIsEstimate);
        Assert.Equal("VND", info.Currency);
        Assert.Equal(2 * 1_200_000 + 3 * 450_000, info.AmountMinor);
        var vip = Assert.Single(info.Lines, l => l.TicketTypeName == "VIP");
        Assert.Equal(2, vip.Quantity);
        Assert.Equal(new[] { "A-1", "B-2" }, vip.SeatLabels);
        Assert.Equal(3, Assert.Single(info.Lines, l => l.TicketTypeName == "GA").Quantity);

        var payment = result.Items[1];
        Assert.Equal(paymentHold.Id, payment.HoldId);
        Assert.NotNull(payment.OrderId);
        Assert.Equal(PendingCheckoutStage.Payment, payment.Stage);
        Assert.Equal(PendingCheckoutState.PendingPayment, payment.Status);
        Assert.False(payment.AmountIsEstimate);
        Assert.Equal(2_572_800, payment.AmountMinor);
        Assert.Equal("VIP", Assert.Single(payment.Lines).TicketTypeName);
    }

    [Fact]
    public async Task List_MarksLapsedAsExpired_HidesCancelledAndOldItems()
    {
        await using var db = NewDb();
        var now = DateTime.UtcNow;
        // Cột status chưa được sweep nhưng hạn đã qua: phải hiện là hết hạn.
        var lapsedOrder = NewOrder(NewHold(HoldStatus.Active, now.AddMinutes(-5)), OrderStatus.PendingPayment);
        db.Orders.Add(lapsedOrder);
        var lapsedHold = NewHold(HoldStatus.Active, now.AddMinutes(-30));
        db.Holds.Add(lapsedHold);
        // Buyer tự hủy đơn chờ thanh toán: đơn Expired + hold Cancelled — không còn là "đang chờ".
        db.Orders.Add(NewOrder(NewHold(HoldStatus.Cancelled, now.AddMinutes(5)), OrderStatus.Expired));
        db.Holds.Add(NewHold(HoldStatus.Cancelled, now.AddMinutes(5)));
        // Quá cửa sổ 24 giờ.
        db.Holds.Add(NewHold(HoldStatus.Expired, now.AddHours(-25)));
        db.Orders.Add(NewOrder(NewHold(HoldStatus.Expired, now.AddHours(-25)), OrderStatus.Expired));
        var active = NewHold(HoldStatus.Active, now.AddMinutes(10));
        db.Holds.Add(active);
        await db.SaveChangesAsync();

        var items = (await Queries(db).ListAsync(Actor, default)).Items;

        Assert.Equal(new[] { active.Id, lapsedOrder.HoldId, lapsedHold.Id }, items.Select(i => i.HoldId));
        Assert.Equal(PendingCheckoutState.Active, items[0].Status);
        Assert.All(items.Skip(1), i => Assert.Equal(PendingCheckoutState.Expired, i.Status));
        Assert.Equal(PendingCheckoutStage.Payment, items[1].Stage);
        Assert.Equal(PendingCheckoutStage.BuyerInfo, items[2].Stage);
    }

    [Fact]
    public async Task List_KeepsHoldVisibleWhenInventoryNoLongerResolves()
    {
        await using var db = NewDb();
        var hold = NewHold(HoldStatus.Active, DateTime.UtcNow.AddMinutes(4));
        hold.Items.Add(new HoldItem { Id = Guid.NewGuid(), InventoryUnitId = Guid.NewGuid(), Quantity = 1, SelectionOrdinal = 1 });
        db.Holds.Add(hold);
        await db.SaveChangesAsync();

        var item = Assert.Single((await Queries(db).ListAsync(Actor, default)).Items);

        Assert.Equal(hold.Id, item.HoldId);
        Assert.Null(item.AmountMinor);
        Assert.Null(item.EventName);
        Assert.Equal(1, Assert.Single(item.Lines).Quantity);
    }

    private sealed class Inventory : IInventoryItemMetadataReader
    {
        public Task<IReadOnlyDictionary<Guid, InventorySeatMetadata>> GetSeatsAsync(
            IReadOnlyCollection<Guid> inventoryUnitIds, CancellationToken cancellationToken = default)
        {
            var known = new Dictionary<Guid, InventorySeatMetadata>
            {
                [SeatA] = new(SeatA, ShowId, VipType, "A", "1"),
                [SeatB] = new(SeatB, ShowId, VipType, "B", "2"),
            };
            return Task.FromResult<IReadOnlyDictionary<Guid, InventorySeatMetadata>>(
                known.Where(k => inventoryUnitIds.Contains(k.Key)).ToDictionary());
        }

        public Task<IReadOnlyDictionary<Guid, Guid>> GetBucketTicketTypeIdsAsync(
            Guid showId, IReadOnlyCollection<Guid> bucketIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, Guid>>(
                bucketIds.Contains(Bucket) && showId == ShowId ? new Dictionary<Guid, Guid> { [Bucket] = GaType } : []);
    }

    private sealed class Catalog : ICatalogTicketTypeReader
    {
        private static TicketTypeValidationDto Type(Guid id, string name, decimal price) => new(
            id, ShowId, name, price, "VND", null, null, true, null, null,
            IsOnSale: true, EventName: "Đêm nhạc mùa đông", ShowStartAt: DateTime.UtcNow.AddDays(7),
            VenueName: "Nhà hát Bến Thành", EventId: EventId);

        public Task<TicketTypeValidationDto?> GetByIdAsync(Guid ticketTypeId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
            IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
        {
            var known = new Dictionary<Guid, TicketTypeValidationDto>
            {
                [VipType] = Type(VipType, "VIP", 1_200_000m),
                [GaType] = Type(GaType, "GA", 450_000m),
            };
            return Task.FromResult<IReadOnlyDictionary<Guid, TicketTypeValidationDto>>(
                known.Where(k => ticketTypeIds.Contains(k.Key)).ToDictionary());
        }

        public Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(Guid showId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
