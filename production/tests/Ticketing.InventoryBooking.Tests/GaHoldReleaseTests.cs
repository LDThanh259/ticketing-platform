using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Application;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// F1-GA fix — test release path cho GA: inventory_bucket_holds + sweep decrement.
/// Bắt buộc trước khi merge (theo review):
///   1. Hold hết hạn -> sweep -> HeldQuantity hoàn trả đúng, row Released.
///   2. Hold chuyển Sold trước khi hết hạn -> bucket_hold Released ngay, sweep sau
///      đó KHÔNG decrement nhầm.
///   3. Nhiều replica sweep song song trên cùng backlog -> không double-decrement.
///   4. Idempotent: gọi sweep lần 2 trên backlog đã xử lý -> 0 row, state giữ nguyên.
/// </summary>
[Collection("InventoryDb")]
public class GaHoldReleaseTests(InventoryTestFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public async Task InitializeAsync() => await db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<ReserveGaResult> HoldGaAsync(Guid bucketId, int qty, Guid holdId, DateTime expiresAt)
    {
        await using var uow = db.CreateUow();
        var dbNow = await uow.BeginAsync(CancellationToken.None);
        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        var result = await service.TryHoldGaCapacityAsync(
            Guid.Parse(InventoryTestFixture.ShowId), bucketId, qty, holdId,
            expiresAt, dbNow, uow.Connection!, uow.Transaction, CancellationToken.None);
        await uow.CommitAsync(CancellationToken.None);
        return result;
    }

    private async Task<int> HeldQuantityAsync(Guid bucketId)
    {
        await using var verify = db.CreateDb();
        return (await verify.InventoryBuckets.FirstAsync(b => b.Id == bucketId)).HeldQuantity;
    }

    private async Task<(int Held, int Sold)> BucketCountersAsync(Guid bucketId)
    {
        await using var verify = db.CreateDb();
        var bucket = await verify.InventoryBuckets.FirstAsync(b => b.Id == bucketId);
        return (bucket.HeldQuantity, bucket.SoldQuantity);
    }

    private async Task<List<(Guid HoldId, int Quantity, bool Released)>> ActiveRowsAsync()
    {
        await using var verify = db.CreateDb();
        return await verify.InventoryBucketHolds
            .Select(bh => new ValueTuple<Guid, int, bool>(bh.HoldId, bh.Quantity, bh.Released))
            .ToListAsync();
    }

    [Fact]
    public async Task HoldExpired_SweepReleases_RestoresHeldQuantity_AndIsIdempotent()
    {
        var bucketId = await db.GetBucketIdAsync();
        var holdId = Guid.NewGuid();

        var hold = await HoldGaAsync(bucketId, 3, holdId, DateTime.UtcNow.AddMinutes(-1));
        Assert.True(hold.Success);
        Assert.Equal(3, await HeldQuantityAsync(bucketId));

        // Pairing atomically created exactly 1 active row
        var rowsAfterHold = await ActiveRowsAsync();
        var row = Assert.Single(rowsAfterHold);
        Assert.Equal((holdId, 3, false), (row.HoldId, row.Quantity, row.Released));

        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());

        // Sweep lần 1 — release đúng 1 row
        var released = await service.ReleaseExpiredGaBatchAsync(500, DateTime.UtcNow.AddSeconds(1), CancellationToken.None);
        Assert.Equal(1, released);
        Assert.Equal(0, await HeldQuantityAsync(bucketId)); // hoàn trả đủ 3

        var rows = await ActiveRowsAsync();
        Assert.Single(rows);
        Assert.True(rows[0].Released);

        // Sweep lần 2 (idempotent) — không còn gì để release, không trừ thêm
        var releasedAgain = await service.ReleaseExpiredGaBatchAsync(500, DateTime.UtcNow.AddMinutes(5), CancellationToken.None);
        Assert.Equal(0, releasedAgain);
        Assert.Equal(0, await HeldQuantityAsync(bucketId));
    }

    [Fact]
    public async Task HoldSoldBeforeExpiry_MarksRowReleased_SweepNeverDecrements()
    {
        var bucketId = await db.GetBucketIdAsync();
        var holdId = Guid.NewGuid();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        var hold = await HoldGaAsync(bucketId, 2, holdId, expiresAt);
        Assert.True(hold.Success);
        Assert.Equal(2, await HeldQuantityAsync(bucketId));

        // Chốt bán TRƯỚC khi hết hạn (GA-only hold: MarkSold không có unit nào)
        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        await service.MarkSoldAsync(
            holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 2 }, CancellationToken.None);

        // bucket_hold phải được đánh dấu Released NGAY trong MarkSold
        var rows = await ActiveRowsAsync();
        var row = Assert.Single(rows);
        Assert.True(row.Released);
        Assert.Equal((0, 2), await BucketCountersAsync(bucketId));

        // Sweep chạy SAU đó (thậm chí với dbNow tương lai) — không còn row active để quét
        var released = await service.ReleaseExpiredGaBatchAsync(500, expiresAt.AddMinutes(5), CancellationToken.None);
        Assert.Equal(0, released);
        Assert.Equal((0, 2), await BucketCountersAsync(bucketId));
    }

    [Fact]
    public async Task ConcurrentSweeps_NoDoubleDecrement()
    {
        var bucketId = await db.GetBucketIdAsync();
        const int holdCount = 6;
        const int qtyPerHold = 5;

        for (var i = 0; i < holdCount; i++)
        {
            // Keep the rows live while seeding: expired rows are now reclaimed inline
            // by the next GA reservation, so they cannot build up for the sweeper test.
            var r = await HoldGaAsync(bucketId, qtyPerHold, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(1));
            Assert.True(r.Success);
        }
        Assert.Equal(holdCount * qtyPerHold, await HeldQuantityAsync(bucketId));

        // 2 "replica" sweep cùng lúc trên cùng backlog
        var s1 = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        var s2 = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        var sweepNow = DateTime.UtcNow.AddMinutes(2);
        var tasks = new[]
        {
            Task.Run(() => s1.ReleaseExpiredGaBatchAsync(500, sweepNow, CancellationToken.None)),
            Task.Run(() => s2.ReleaseExpiredGaBatchAsync(500, sweepNow, CancellationToken.None))
        };
        var results = await Task.WhenAll(tasks);

        // Tổng số row release giữa các replica == đúng số row (không ai xử lý trùng)
        var totalReleased = results.Sum();
        output.WriteLine($"Replica releases: [{results[0]}, {results[1]}] (expected total {holdCount})");
        Assert.Equal(holdCount, totalReleased);

        // INVARIANT: HeldQuantity giảm đúng MỘT lần — về 0
        Assert.Equal(0, await HeldQuantityAsync(bucketId));

        // Tất cả row đều Released
        Assert.All(await ActiveRowsAsync(), r => Assert.True(r.Released));
    }

    [Fact]
    public async Task CapacityStillEnforced_WithPairingActive()
    {
        // Regression guard: CTE mới phải giữ nguyên semantics capacity —
        // seed capacity=100, hold 100 OK, hold thêm 1 nữa phải fail và KHÔNG sinh row pairing
        var bucketId = await db.GetBucketIdAsync();
        var ok = await HoldGaAsync(bucketId, 100, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(15));
        Assert.True(ok.Success);

        var fail = await HoldGaAsync(bucketId, 1, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(15));
        Assert.False(fail.Success);

        var rows = await ActiveRowsAsync();
        Assert.Single(rows); // chỉ có pairing của hold thành công
    }

    [Fact]
    public async Task MarkSold_CounterMismatch_RollsBackAllocation()
    {
        var bucketId = await db.GetBucketIdAsync();
        var holdId = Guid.NewGuid();
        var hold = await HoldGaAsync(bucketId, 2, holdId, DateTime.UtcNow.AddMinutes(15));
        Assert.True(hold.Success);

        await using (var corrupt = db.CreateDb())
        {
            await corrupt.Database.ExecuteSqlRawAsync(
                "UPDATE inventory_buckets SET \"HeldQuantity\" = 0 WHERE \"Id\" = {0}", bucketId);
        }

        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.MarkSoldAsync(
            holdId, DateTime.UtcNow, [], new Dictionary<Guid, int> { [bucketId] = 2 }, CancellationToken.None));

        var rows = await ActiveRowsAsync();
        var row = Assert.Single(rows);
        Assert.False(row.Released);
        Assert.Equal((0, 0), await BucketCountersAsync(bucketId));
    }
}
