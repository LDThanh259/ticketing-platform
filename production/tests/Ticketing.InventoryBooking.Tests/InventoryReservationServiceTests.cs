using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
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
        await using var context = db.CreateDb();
        var service = new InventoryReservationService(context, new NullAvailabilityNotifier());
        var dbNow = DateTime.UtcNow;
        return await service.TryHoldSeatsAsync(
            Guid.Parse(InventoryTestFixture.ShowId), [unitId], holdId,
            dbNow.AddMinutes(15), dbNow, CancellationToken.None);
    }

    private async Task<ReserveGaResult> TryHoldGaAsync(Guid bucketId, int qty, Guid holdId)
    {
        await using var context = db.CreateDb();
        var service = new InventoryReservationService(context, new NullAvailabilityNotifier());
        var dbNow = DateTime.UtcNow;
        return await service.TryHoldGaCapacityAsync(
            Guid.Parse(InventoryTestFixture.ShowId), bucketId, qty, holdId,
            dbNow.AddMinutes(15), dbNow, CancellationToken.None);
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
        var dbNow = DateTime.UtcNow;
        await using var context = db.CreateDb();
        var service = new InventoryReservationService(context, new NullAvailabilityNotifier());
        var result = await service.TryHoldSeatsAsync(
            Guid.Parse(InventoryTestFixture.ShowId), unitIds, holdId,
            dbNow.AddMinutes(15), dbNow, CancellationToken.None);

        // Assert: all-or-nothing — must fail
        Assert.False(result.Success);
        Assert.Equal(0, result.ReservedCount);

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
    public async Task ReleaseExpired_ReturnsSeatToAvailable()
    {
        var unitId = await db.GetFirstAvailableUnitIdAsync();

        // Hold với expiry ở QUÁ KHỨ (đã hết hạn)
        var holdId = Guid.NewGuid();
        var dbNow = DateTime.UtcNow;
        var expiredExpiry = dbNow.AddMinutes(-5);
        await using (var context = db.CreateDb())
        {
            var service = new InventoryReservationService(context, new NullAvailabilityNotifier());
            await service.TryHoldSeatsAsync(
                Guid.Parse(InventoryTestFixture.ShowId), [unitId], holdId,
                expiredExpiry, dbNow, CancellationToken.None);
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
}

[CollectionDefinition("InventoryDb")]
public class InventoryDbCollection : ICollectionFixture<InventoryTestFixture> { }
