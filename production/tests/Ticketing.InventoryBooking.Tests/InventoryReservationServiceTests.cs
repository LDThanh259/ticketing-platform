using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain.Enums;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 2 — Concurrency tests cho IInventoryReservationService.
/// Chạy trên Postgres thật (row lock, conditional UPDATE, CHECK constraint).
/// </summary>
[Collection("InventoryDb")]
public class InventoryReservationConcurrencyTests(InventoryTestFixture db, ITestOutputHelper output)
    : IAsyncLifetime
{
    public async Task InitializeAsync() => await db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<ReserveSeatsResult> TryHoldSeatAsync(Guid unitId, Guid holdId)
    {
        await using var uow = db.CreateUow();
        var dbNow = await uow.BeginAsync(CancellationToken.None);
        var conn = uow.Connection!;
        var tx = uow.Transaction;
        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        var result = await service.TryHoldSeatsAsync(
            Guid.Parse(InventoryTestFixture.ShowId), [unitId], holdId,
            dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);
        await uow.CommitAsync(CancellationToken.None);
        return result;
    }

    private async Task<ReserveGaResult> TryHoldGaAsync(Guid bucketId, int qty, Guid holdId, DateTime? expiry = null)
    {
        await using var uow = db.CreateUow();
        var dbNow = await uow.BeginAsync(CancellationToken.None);
        var conn = uow.Connection!;
        var tx = uow.Transaction;
        var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
        var result = await service.TryHoldGaCapacityAsync(
            Guid.Parse(InventoryTestFixture.ShowId), bucketId, qty, holdId,
            expiry ?? dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);
        await uow.CommitAsync(CancellationToken.None);
        return result;
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    public async Task ReservedSeat_NContenders_ExactlyOneHoldSucceeds(int concurrency)
    {
        var unitId = await db.GetFirstAvailableUnitIdAsync();
        var results = new ConcurrentBag<ReserveSeatsResult>();
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            var result = await TryHoldSeatAsync(unitId, Guid.NewGuid());
            results.Add(result);
        }));

        await Task.WhenAll(tasks);
        sw.Stop();

        var succeeded = results.Count(r => r.Success);
        var latencies = Enumerable.Empty<long>(); // service không đo latency

        output.WriteLine($"=== Reserved Seat Concurrency: {concurrency} requests ===");
        output.WriteLine($"  Total time: {sw.ElapsedMilliseconds}ms");
        output.WriteLine($"  Succeeded:  {succeeded}");
        output.WriteLine($"  Failed:     {results.Count(r => !r.Success)}");

        // INVARIANT: exactly one success
        Assert.Equal(1, succeeded);

        // INVARIANT: no overbooking — only 1 unit is Held now
        await using (var verify = db.CreateDb())
        {
            var heldCount = await verify.InventoryUnits
                .CountAsync(u => u.Id == unitId && u.Status == InventoryUnitStatus.Held);
            Assert.Equal(1, heldCount);
        }
    }

    [Theory]
    [InlineData(200)]   // capacity=100 (seed), 200 contenders x 1
    [InlineData(300)]   // capacity=100 (seed), 300 contenders x 1
    public async Task GaDemandExceedsCapacity_TotalHeldNeverExceedsCapacity(int concurrency)
    {
        var bucketId = await db.GetBucketIdAsync();
        await using var seedDb = db.CreateDb();
        var capacity = (await seedDb.InventoryBuckets.FirstAsync(b => b.Id == bucketId)).SellableCapacity;

        var results = new ConcurrentBag<ReserveGaResult>();
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            var result = await TryHoldGaAsync(bucketId, 1, Guid.NewGuid());
            results.Add(result);
        }));

        await Task.WhenAll(tasks);
        sw.Stop();

        var succeeded = results.Count(r => r.Success);
        output.WriteLine($"=== GA Capacity Test: {concurrency} requests, capacity={capacity} ===");
        output.WriteLine($"  Succeeded: {succeeded}/{concurrency}");
        output.WriteLine($"  Total time: {sw.ElapsedMilliseconds}ms");

        // INVARIANT: not more than capacity succeed
        Assert.True(succeeded <= capacity, $"succeeded {succeeded} > capacity {capacity}");

        // INVARIANT: DB state respects capacity
        await using var verify = db.CreateDb();
        var bucket = await verify.InventoryBuckets.FirstAsync(b => b.Id == bucketId);
        Assert.True(bucket.HeldQuantity + bucket.SoldQuantity <= bucket.SellableCapacity);
    }

    [Fact]
    public async Task MultiSeatSelection_OneSeatUnavailable_NoSeatsHeld()
    {
        // Arrange: 3 seats, hold seat[1] first
        var unitIds = await db.GetAvailableUnitIdsAsync(3);
        Assert.True(unitIds.Count >= 3, "need 3 available seats");

        var blocker = await TryHoldSeatAsync(unitIds[1], Guid.NewGuid());
        Assert.True(blocker.Success);

        // Act: try to hold all 3 (including already-held)
        var holdId = Guid.NewGuid();
        await using (var uow = db.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var conn = uow.Connection!;
            var tx = uow.Transaction;
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var result = await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), unitIds, holdId,
                dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);

            // Assert: all-or-nothing — must fail (không giữ được toàn bộ)
            Assert.False(result.Success);
            // ReservedCount = số ghế đã giữ thành công (2/3) — nhưng handler rollback nên
            // không giữ sót ghế. Assert quan trọng là Success=false.
            await uow.RollbackAsync(CancellationToken.None);
        }

        // INVARIANT: seat[0] and seat[2] remain Available (no partial hold)
        await using var verify = db.CreateDb();
        var states = await verify.InventoryUnits
            .Where(u => unitIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Status })
            .ToListAsync();

        var seat0 = states.First(s => s.Id == unitIds[0]).Status;
        var seat2 = states.First(s => s.Id == unitIds[2]).Status;
        Assert.Equal(InventoryUnitStatus.Available, seat0);
        Assert.Equal(InventoryUnitStatus.Available, seat2);
    }

    [Fact]
    public async Task GaFullOfExpiredHoldsLockedBySweeper_ReturnsRetryableInsteadOfSoldOut()
    {
        var bucketId = await db.GetBucketIdAsync();
        var expired = await TryHoldGaAsync(bucketId, 100, Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-1));
        Assert.True(expired.Success);

        await using var sweeper = new NpgsqlConnection(db.ConnectionString);
        await sweeper.OpenAsync();
        await using var sweepTransaction = await sweeper.BeginTransactionAsync();
        await using (var lockExpired = new NpgsqlCommand("""
            SELECT "Id" FROM "inventory_bucket_holds"
            WHERE "BucketId" = @bucket_id AND "Released" = FALSE
            FOR UPDATE
            """, sweeper, sweepTransaction))
        {
            lockExpired.Parameters.AddWithValue("bucket_id", bucketId);
            Assert.NotNull(await lockExpired.ExecuteScalarAsync());
        }

        // The expiry worker owns the expired pairing row. A new request must ask the
        // buyer to retry briefly instead of reporting that this full bucket is sold out.
        var result = await TryHoldGaAsync(bucketId, 1, Guid.NewGuid());
        Assert.False(result.Success);
        Assert.True(result.Retryable);
        Assert.Equal(100, result.Available);
        await sweepTransaction.RollbackAsync();
    }

    [Fact]
    public async Task MarkSold_PartialSeatOwnershipLoss_ThrowsAndDoesNotSellOtherSeat()
    {
        var unitIds = await db.GetAvailableUnitIdsAsync(2);
        var holdId = Guid.NewGuid();

        await using (var uow = db.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var held = await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), unitIds, holdId,
                dbNow.AddMinutes(15), dbNow, uow.Connection!, uow.Transaction, CancellationToken.None);
            Assert.True(held.Success);
            await uow.CommitAsync(CancellationToken.None);
        }

        // Simulate another transaction reclaiming just one seat after its ownership
        // changed. Settlement must reject the entire batch before selling either seat.
        await using (var db2 = db.CreateDb())
        {
            await db2.InventoryUnits
                .Where(unit => unit.Id == unitIds[1])
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(unit => unit.Status, InventoryUnitStatus.Available)
                    .SetProperty(unit => unit.ActiveHoldId, (Guid?)null)
                    .SetProperty(unit => unit.HoldExpiresAt, (DateTime?)null));
        }

        await using (var db3 = db.CreateDb())
        {
            var service = new InventoryReservationService(db3, new NullAvailabilityNotifier());
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.MarkSoldAsync(
                holdId, DateTime.UtcNow, unitIds, new Dictionary<Guid, int>(), CancellationToken.None));
        }

        await using var verify = db.CreateDb();
        var states = await verify.InventoryUnits.AsNoTracking()
            .Where(unit => unitIds.Contains(unit.Id))
            .ToDictionaryAsync(unit => unit.Id);
        Assert.Equal(InventoryUnitStatus.Held, states[unitIds[0]].Status);
        Assert.Equal(holdId, states[unitIds[0]].ActiveHoldId);
        Assert.Null(states[unitIds[0]].SoldAt);
        Assert.Equal(InventoryUnitStatus.Available, states[unitIds[1]].Status);
        Assert.Null(states[unitIds[1]].SoldAt);
    }

    [Fact]
    public async Task ReleaseExpired_ReturnsSeatToAvailable()
    {
        var unitId = await db.GetFirstAvailableUnitIdAsync();

        // Hold với expiry ở QUÁ KHỨ (đã hết hạn)
        var holdId = Guid.NewGuid();
        await using (var uow = db.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var conn = uow.Connection!;
            var tx = uow.Transaction;
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var expiredExpiry = dbNow.AddMinutes(-5);
            await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), [unitId], holdId,
                expiredExpiry, dbNow, conn, tx, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
        }

        // Release expired (dbNow = now — hold đã hết hạn vì expiry < dbNow)
        var released = 0;
        await using (var context = db.CreateDb())
        {
            var service = new InventoryReservationService(context, new NullAvailabilityNotifier());
            released = await service.ReleaseExpiredBatchAsync(100, DateTime.UtcNow, CancellationToken.None);
        }

        Assert.True(released >= 1);

        // Seat back to Available
        await using var verify = db.CreateDb();
        var status = await verify.InventoryUnits
            .Where(u => u.Id == unitId)
            .Select(u => u.Status)
            .FirstAsync();
        Assert.Equal(InventoryUnitStatus.Available, status);
    }

    [Fact]
    public async Task HoldSeats_VersionIncrementsAfterEachHold()
    {
        // Lấy 2 ghế để test Version increment
        var unitIds = await db.GetAvailableUnitIdsAsync(2);
        Assert.True(unitIds.Count >= 2, "Need at least 2 seats for this test");

        // Đọc Version trước
        await using (var pre = db.CreateDb())
        {
            var unit = await pre.InventoryUnits.FirstAsync(u => u.Id == unitIds[0]);
            Assert.Equal(0, unit.Version); // mới seed → Version = 0
        }

        // Hold lần 1 → Version = 1
        var holdId1 = Guid.NewGuid();
        await using (var uow = db.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var conn = uow.Connection!;
            var tx = uow.Transaction;
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var result = await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), unitIds, holdId1,
                dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);
            Assert.True(result.Success);
            await uow.CommitAsync(CancellationToken.None);
        }

        // Verify Version = 1 sau hold
        await using (var v1 = db.CreateDb())
        {
            foreach (var id in unitIds)
            {
                var unit = await v1.InventoryUnits.FirstAsync(u => u.Id == id);
                Assert.Equal(1, unit.Version);
            }
        }

        // Release expired
        await using (var rel = db.CreateDb())
        {
            var service = new InventoryReservationService(rel, new NullAvailabilityNotifier());
            await service.ReleaseExpiredBatchAsync(100, DateTime.UtcNow.AddMinutes(20), CancellationToken.None);
        }

        // Hold lần 2 (cùng ghế) → Version = 2
        var holdId2 = Guid.NewGuid();
        await using (var uow2 = db.CreateUow())
        {
            var dbNow = await uow2.BeginAsync(CancellationToken.None);
            var conn = uow2.Connection!;
            var tx = uow2.Transaction;
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var result = await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), unitIds, holdId2,
                dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);
            Assert.True(result.Success);
            await uow2.CommitAsync(CancellationToken.None);
        }

        // Verify Version = 2 (tăng 2 lần: 0→1→2)
        await using (var v2 = db.CreateDb())
        {
            foreach (var id in unitIds)
            {
                var unit = await v2.InventoryUnits.FirstAsync(u => u.Id == id);
                // Version = 3: 0 (seed) → 1 (hold 1) → 2 (release) → 3 (hold 2)
                // ReleaseExpiredBatchAsync cũng tăng Version (SET Version = Version + 1)
                Assert.Equal(3, unit.Version);
            }
        }
    }

    [Fact]
    public async Task HoldSeats_DeterministicLockOrder_SortsIds()
    {
        // Gọi TryHoldSeatsAsync với ID không theo thứ tự, verify service không throw
        // và thành công (xác nhận sort không làm hỏng logic).
        // Deadlock test thật cần tải cao — đây là contract check.
        var unitIds = await db.GetAvailableUnitIdsAsync(3);
        Assert.True(unitIds.Count >= 3);

        // Đảo ngược thứ tự — service phải sort lại
        var unsorted = unitIds.OrderByDescending(x => x).ToList();

        var holdId = Guid.NewGuid();
        await using (var uow = db.CreateUow())
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            var conn = uow.Connection!;
            var tx = uow.Transaction;
            var service = new InventoryReservationService(db.CreateDb(), new NullAvailabilityNotifier());
            var result = await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), unsorted, holdId,
                dbNow.AddMinutes(15), dbNow, conn, tx, CancellationToken.None);
            Assert.True(result.Success);
            Assert.Equal(3, result.ReservedCount);
            await uow.CommitAsync(CancellationToken.None);
        }
    }
}

[CollectionDefinition("InventoryDb")]
public class InventoryDbCollection : ICollectionFixture<InventoryTestFixture> { }
