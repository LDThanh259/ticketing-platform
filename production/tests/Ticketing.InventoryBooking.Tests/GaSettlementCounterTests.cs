using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// GA settlement: HeldQuantity -> SoldQuantity đúng MỘT lần.
///
/// Bối cảnh: <c>MarkSoldAsync</c> đã có CTE chuyển counter và đã được test khi gọi
/// trực tiếp (GaHoldReleaseTests). Nhưng PaymentSettlementService gọi nó với
/// <c>InventoryDbContext</c> đã ENLIST vào transaction của UoW — nhánh khác hẳn
/// (ownsTransaction=false). Toàn bộ test settlement của Payment lại dùng
/// StubInventoryReservation nên nhánh này CHƯA TỪNG được chạy trên PostgreSQL thật.
/// Các test dưới đây chạy đúng nhánh enlistment đó.
/// </summary>
[Collection("BookingDb")]
public class GaSettlementCounterTests(BookingTestFixture fixture, ITestOutputHelper output) : IAsyncLifetime
{
    public async Task InitializeAsync() => await fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static Guid ShowId => Guid.Parse(BookingTestFixture.ShowId);
    private static CancellationToken Ct => CancellationToken.None;

    /// <summary>Giữ GA qua đúng đường production (TryHoldGaCapacityAsync trong UoW).</summary>
    private async Task HoldGaAsync(Guid bucketId, int qty, Guid holdId, DateTime expiresAt)
    {
        await using var uow = fixture.CreateUow();
        var dbNow = await uow.BeginAsync(Ct);
        var service = new InventoryReservationService(fixture.CreateInventoryDb(), new NullAvailabilityNotifier());
        var r = await service.TryHoldGaCapacityAsync(
            ShowId, bucketId, qty, holdId, expiresAt, dbNow, uow.Connection!, uow.Transaction, Ct);
        Assert.True(r.Success, $"GA hold failed: available={r.Available}");
        await uow.CommitAsync(Ct);
    }

    private async Task HoldSeatAsync(Guid unitId, Guid holdId, DateTime expiresAt)
    {
        await using var uow = fixture.CreateUow();
        var dbNow = await uow.BeginAsync(Ct);
        var service = new InventoryReservationService(fixture.CreateInventoryDb(), new NullAvailabilityNotifier());
        var r = await service.TryHoldSeatsAsync(
            ShowId, new[] { unitId }, holdId, expiresAt, dbNow, uow.Connection!, uow.Transaction, Ct);
        Assert.True(r.Success, "Seat hold failed.");
        await uow.CommitAsync(Ct);
    }

    /// <summary>Tạo Hold + Order trong booking DB đúng như checkout đã làm.</summary>
    private async Task<Order> SeedBookingOrderAsync(
        Guid holdId, DateTime expiresAt, Guid? seatId, (Guid BucketId, int Qty)? ga)
    {
        await using var db = fixture.CreateBookingDb();
        var hold = new Hold
        {
            Id = holdId,
            ShowId = ShowId,
            ActorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
            Status = HoldStatus.Active,
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow,
            Items = new List<HoldItem>()
        };

        if (seatId is not null)
        {
            hold.Items.Add(new HoldItem
            {
                Id = Guid.NewGuid(), HoldId = holdId, InventoryUnitId = seatId, Quantity = 1
            });
        }

        if (ga is not null)
        {
            hold.Items.Add(new HoldItem
            {
                Id = Guid.NewGuid(), HoldId = holdId, BucketId = ga.Value.BucketId, Quantity = ga.Value.Qty
            });
        }

        db.Holds.Add(hold);
        await db.SaveChangesAsync();

        var order = new Order
        {
            Id = Guid.NewGuid(),
            HoldId = holdId,
            ActorId = hold.ActorId,
            Status = OrderStatus.PendingPayment,
            AmountMinor = 100_000,
            Currency = "VND",
            ExpiresAt = expiresAt,
            CreatedAt = DateTime.UtcNow
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    /// <summary>
    /// Gọi MarkSoldAsync với InventoryDbContext ĐÃ ENLIST trong UoW — y hệt
    /// PaymentSettlementService (dòng 124 uow.Enlist(inventoryDb) rồi gọi MarkSold).
    /// Đây là nhánh ownsTransaction = false.
    /// </summary>
    private async Task SettleAsync(
        Guid holdId, DateTime dbNow, IReadOnlyCollection<Guid> seatIds,
        IReadOnlyDictionary<Guid, int> buckets, bool commit = true)
    {
        await using var uow = fixture.CreateUow();
        await uow.BeginAsync(Ct);
        var invDb = fixture.CreateInventoryDb();
        uow.Enlist(invDb);
        var service = new InventoryReservationService(invDb, new NullAvailabilityNotifier());

        await service.MarkSoldAsync(holdId, dbNow, seatIds, buckets, Ct);

        if (commit) await uow.CommitAsync(Ct);
        else await uow.RollbackAsync(Ct);
    }

    private async Task<(int Held, int Sold, int Capacity)> BucketAsync(Guid bucketId)
    {
        await using var db = fixture.CreateInventoryDb();
        var b = await db.InventoryBuckets.AsNoTracking().FirstAsync(x => x.Id == bucketId);
        return (b.HeldQuantity, b.SoldQuantity, b.SellableCapacity);
    }

    private async Task<List<(Guid HoldId, int Quantity, bool Released)>> BucketHoldRowsAsync()
    {
        await using var db = fixture.CreateInventoryDb();
        return await db.InventoryBucketHolds.AsNoTracking()
            .Select(x => new ValueTuple<Guid, int, bool>(x.HoldId, x.Quantity, x.Released))
            .ToListAsync();
    }

    // ======================================================================
    // INVARIANT: chuyển held -> sold đúng một lần
    // ======================================================================

    [Fact]
    public async Task GaOnly_Settlement_MovesHeldToSold_ExactlyOnce()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await HoldGaAsync(bucketId, 3, holdId, expiresAt);
        Assert.Equal((3, 0, 100), await BucketAsync(bucketId));
        await SeedBookingOrderAsync(holdId, expiresAt, seatId: null, ga: (bucketId, 3));

        await SettleAsync(holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 3 });

        var after = await BucketAsync(bucketId);
        output.WriteLine($"after settlement: held={after.Held} sold={after.Sold}");
        Assert.Equal(0, after.Held);
        Assert.Equal(3, after.Sold);
        Assert.Equal(100, after.Capacity);

        // Tổng không đổi, còn lại = capacity - sold - held
        Assert.Equal(97, after.Capacity - after.Sold - after.Held);

        // bucket_hold consumed
        var row = Assert.Single(await BucketHoldRowsAsync());
        Assert.Equal((holdId, 3, true), row);
    }

    [Fact]
    public async Task MixedSeatAndGa_Settlement_MovesBoth()
    {
        var (seat1, seat2, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await HoldSeatAsync(seat1, holdId, expiresAt);
        await HoldGaAsync(bucketId, 2, holdId, expiresAt);
        await SeedBookingOrderAsync(holdId, expiresAt, seat1, (bucketId, 2));

        await SettleAsync(holdId, DateTime.UtcNow, new[] { seat1 }, new Dictionary<Guid, int> { [bucketId] = 2 });

        Assert.Equal((0, 2, 100), await BucketAsync(bucketId));

        await using var inv = fixture.CreateInventoryDb();
        var unit = await inv.InventoryUnits.AsNoTracking().FirstAsync(u => u.Id == seat1);
        Assert.Equal(InventoryUnitStatus.Sold, unit.Status);
        Assert.Null(unit.ActiveHoldId);

        // Ghế còn lại không bị đụng
        var other = await inv.InventoryUnits.AsNoTracking().FirstAsync(u => u.Id == seat2);
        Assert.Equal(InventoryUnitStatus.Available, other.Status);
    }

    [Fact]
    public async Task RepeatedSettlement_SameHold_DoesNotDoubleCount()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await HoldGaAsync(bucketId, 4, holdId, expiresAt);
        await SeedBookingOrderAsync(holdId, expiresAt, seatId: null, ga: (bucketId, 4));

        await SettleAsync(holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 4 });
        Assert.Equal((0, 4, 100), await BucketAsync(bucketId));

        // Lần 2 với cùng hold: bucket_hold đã Released nên không còn row active ->
        // phải throw chứ KHÔNG được cộng thêm vào SoldQuantity.
        var threw = false;
        try
        {
            await SettleAsync(holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 4 });
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        output.WriteLine($"second settlement threw={threw}");
        Assert.True(threw, "Re-selling an already-released GA hold must fail, not silently succeed.");

        // Bất biến: SoldQuantity KHÔNG tăng gấp đôi.
        Assert.Equal((0, 4, 100), await BucketAsync(bucketId));
    }

    [Fact]
    public async Task ConcurrentSettlement_SameHold_CountsExactlyOnce()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await HoldGaAsync(bucketId, 5, holdId, expiresAt);
        await SeedBookingOrderAsync(holdId, expiresAt, seatId: null, ga: (bucketId, 5));

        var dbNow = DateTime.UtcNow;
        var results = await Task.WhenAll(
            Task.Run(() => TrySettle(holdId, dbNow, bucketId)),
            Task.Run(() => TrySettle(holdId, dbNow, bucketId)));

        output.WriteLine($"concurrent outcomes: [{string.Join(", ", results)}]");
        Assert.Equal(1, results.Count(r => r));

        Assert.Equal((0, 5, 100), await BucketAsync(bucketId));
        return;

        async Task<bool> TrySettle(Guid id, DateTime now, Guid bucket)
        {
            try
            {
                await SettleAsync(id, now, [], new Dictionary<Guid, int> { [bucket] = 5 });
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException or Npgsql.PostgresException)
            {
                return false;
            }
        }
    }

    [Fact]
    public async Task RollbackMidSettlement_LeavesCountersAndHoldUnchanged()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        await HoldGaAsync(bucketId, 6, holdId, expiresAt);
        await SeedBookingOrderAsync(holdId, expiresAt, seatId: null, ga: (bucketId, 6));
        Assert.Equal((6, 0, 100), await BucketAsync(bucketId));

        // MarkSold chạy thành công rồi rollback -> phải không có gì thay đổi.
        await SettleAsync(holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 6 },
            commit: false);

        Assert.Equal((6, 0, 100), await BucketAsync(bucketId));
        var row = Assert.Single(await BucketHoldRowsAsync());
        Assert.Equal((holdId, 6, false), row);

        // Order vẫn PendingPayment — không lệch với inventory.
        await using var bk = fixture.CreateBookingDb();
        var order = await bk.Orders.AsNoTracking().SingleAsync(o => o.HoldId == holdId);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Null(order.PaidAt);

        var holdRow = await bk.Holds.AsNoTracking().SingleAsync(h => h.Id == holdId);
        Assert.Equal(HoldStatus.Active, holdRow.Status);
    }

    [Fact]
    public async Task ExpiredHold_IsNotSold_AndSweepStillSeesAllocation()
    {
        var (_, _, bucketId) = await fixture.GetSeedIdsAsync();
        var holdId = Guid.NewGuid();

        // Hold đã hết hạn -> MarkSold phải fail, và sweep vẫn phải hoàn trả đúng 1 lần.
        await HoldGaAsync(bucketId, 3, holdId, DateTime.UtcNow.AddMinutes(-1));
        await SeedBookingOrderAsync(holdId, DateTime.UtcNow.AddMinutes(-1), seatId: null, ga: (bucketId, 3));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SettleAsync(holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 3 }));

        Assert.Equal((3, 0, 100), await BucketAsync(bucketId));

        var service = new InventoryReservationService(fixture.CreateInventoryDb(), new NullAvailabilityNotifier());
        var released = await service.ReleaseExpiredGaBatchAsync(500, DateTime.UtcNow.AddSeconds(1), Ct);
        Assert.Equal(1, released);
        Assert.Equal((0, 0, 100), await BucketAsync(bucketId));

        // Sweep lần 2 không decrement thêm.
        Assert.Equal(0, await service.ReleaseExpiredGaBatchAsync(500, DateTime.UtcNow.AddHours(1), Ct));
        Assert.Equal((0, 0, 100), await BucketAsync(bucketId));
    }
}
