using System.Collections.Concurrent;
using System.Diagnostics;
using BookingConcurrencySpike.Data;
using BookingConcurrencySpike.Domain;
using BookingConcurrencySpike.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace BookingConcurrencySpike.Tests;

/// <summary>
/// Concurrency tests: multiple concurrent requests competing for the same seat.
/// Verifies: exactly one hold succeeds, no overbooking, no partial holds.
/// Tests: 100 / 500 / 1000 concurrent requests.
/// </summary>
[Collection("Database")]
public class ConcurrencyTests(TestDatabaseFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    public async Task ReservedSeat_NContenders_ExactlyOneHoldSucceeds(int concurrency)
    {
        // Arrange
        var unitId = await db.GetFirstAvailableUnitIdAsync();
        var dataSource = db.DataSource;
        var results = new ConcurrentBag<HoldResult>();
        var sw = Stopwatch.StartNew();

        // Act: N concurrent requests for the same seat
        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            var spikeDb = new SpikeDb(dataSource);
            var holdSvc = new HoldService(spikeDb, NullLogger<HoldService>.Instance);
            var req = new CreateReservedHoldRequest(
                ShowId: TestDatabaseFixture.ShowId,
                InventoryUnitIds: [unitId],
                ActorId: $"actor-{i}",
                IdempotencyKey: $"idem-reserved-{i}-{Guid.NewGuid()}",
                RequestFingerprint: $"fp-{i}"
            );
            var result = await holdSvc.CreateReservedHoldAsync(req);
            results.Add(result);
        }));

        await Task.WhenAll(tasks);
        sw.Stop();

        // Assert
        var succeeded = results.Count(r => r.Status == HoldResultStatus.Created);
        var replays = results.Count(r => r.Status == HoldResultStatus.IdempotentReplay);
        var unavailable = results.Count(r => r.Status == HoldResultStatus.InventoryUnavailable);
        var deadlocks = results.Count(r => r.Status == HoldResultStatus.Deadlock);
        var errors = results.Count(r => r.Status == HoldResultStatus.Error);

        var latencies = results.Select(r => r.LatencyMs).OrderBy(x => x).ToList();
        var p50 = latencies[(int)(latencies.Count * 0.50)];
        var p95 = latencies[(int)(latencies.Count * 0.95)];
        var p99 = latencies[(int)(latencies.Count * 0.99)];

        output.WriteLine($"=== Reserved Seat Concurrency: {concurrency} requests ===");
        output.WriteLine($"  Total time:   {sw.ElapsedMilliseconds}ms");
        output.WriteLine($"  Succeeded:    {succeeded}");
        output.WriteLine($"  Unavailable:  {unavailable}");
        output.WriteLine($"  Deadlocks:    {deadlocks}");
        output.WriteLine($"  Errors:       {errors}");
        output.WriteLine($"  Replays:      {replays}");
        output.WriteLine($"  p50={p50}ms  p95={p95}ms  p99={p99}ms");

        // INVARIANT: Exactly one success
        succeeded.Should().Be(1, because: "only one request can hold an available seat");

        // INVARIANT: No partial holds — active hold count for this unit must be exactly 1
        var activeHolds = await db.CountActiveHoldsForUnitAsync(unitId);
        activeHolds.Should().Be(1, because: "seat must have exactly one active hold");

        // INVARIANT: All others must have failed cleanly
        (unavailable + deadlocks + errors).Should().Be(concurrency - 1 - replays);
    }

    [Fact]
    public async Task MultiSeatSelection_OneSeatUnavailable_NoSeatsHeld()
    {
        // Arrange: get 3 seats, manually hold the second one
        var unitIds = await db.GetAvailableUnitIdsAsync(3);
        unitIds.Should().HaveCountGreaterOrEqualTo(3, because: "need 3 available seats");

        // Hold seat[1] with a different actor first
        var spikeDb = new SpikeDb(db.DataSource);
        var holdSvc = new HoldService(spikeDb, NullLogger<HoldService>.Instance);

        var firstHold = await holdSvc.CreateReservedHoldAsync(new CreateReservedHoldRequest(
            ShowId: TestDatabaseFixture.ShowId,
            InventoryUnitIds: [unitIds[1]],
            ActorId: "blocker-actor",
            IdempotencyKey: $"idem-blocker-{Guid.NewGuid()}",
            RequestFingerprint: "fp-blocker"
        ));
        firstHold.Status.Should().Be(HoldResultStatus.Created);

        // Act: try to hold all 3 seats including the already-held one
        var result = await holdSvc.CreateReservedHoldAsync(new CreateReservedHoldRequest(
            ShowId: TestDatabaseFixture.ShowId,
            InventoryUnitIds: unitIds,
            ActorId: "test-actor",
            IdempotencyKey: $"idem-multi-{Guid.NewGuid()}",
            RequestFingerprint: "fp-multi"
        ));

        output.WriteLine($"MultiSeatSelection result: Status={result.Status}, ErrorMessage={result.ErrorMessage}");
        // Assert: all-or-nothing — must fail
        result.Status.Should().Be(HoldResultStatus.InventoryUnavailable);

        // INVARIANT: seat[0] and seat[2] must remain AVAILABLE (no partial hold)
        var activeForSeat0 = await db.CountActiveHoldsForUnitAsync(unitIds[0]);
        var activeForSeat2 = await db.CountActiveHoldsForUnitAsync(unitIds[2]);
        activeForSeat0.Should().Be(0, because: "partial hold must not occur — seat[0] should be available");
        activeForSeat2.Should().Be(0, because: "partial hold must not occur — seat[2] should be available");
    }
}

/// <summary>
/// GA capacity tests: total demand > capacity, verify no overbooking.
/// </summary>
[Collection("Database")]
public class GaCapacityTests(TestDatabaseFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GaDemandExceedsCapacity_TotalHeldNeverExceedsCapacity()
    {
        // VIP bucket: capacity=100
        var bucketId = await db.GetBucketIdAsync(TestDatabaseFixture.TtVip);
        const int capacity = 100;
        const int concurrency = 200; // 2× capacity to force contention
        const int qtyPerRequest = 1;

        var results = new ConcurrentBag<HoldResult>();
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            var spikeDb = new SpikeDb(db.DataSource);
            var holdSvc = new HoldService(spikeDb, NullLogger<HoldService>.Instance);
            var result = await holdSvc.CreateGaHoldAsync(new CreateGaHoldRequest(
                ShowId: TestDatabaseFixture.ShowId,
                BucketId: bucketId,
                Quantity: qtyPerRequest,
                ActorId: $"ga-actor-{i}",
                IdempotencyKey: $"idem-ga-{i}-{Guid.NewGuid()}",
                RequestFingerprint: $"fp-ga-{i}"
            ));
            results.Add(result);
        }));

        await Task.WhenAll(tasks);
        sw.Stop();

        var succeeded = results.Count(r => r.Status == HoldResultStatus.Created);
        var latencies = results.Select(r => r.LatencyMs).OrderBy(x => x).ToList();

        output.WriteLine($"=== GA Capacity Test: {concurrency} requests, capacity={capacity} ===");
        output.WriteLine($"  Succeeded: {succeeded}/{concurrency}");
        output.WriteLine($"  Total time: {sw.ElapsedMilliseconds}ms");
        output.WriteLine($"  p50={latencies[(int)(latencies.Count * 0.50)]}ms  p95={latencies[(int)(latencies.Count * 0.95)]}ms  p99={latencies[(int)(latencies.Count * 0.99)]}ms");

        // INVARIANT: not more than capacity can succeed
        succeeded.Should().BeLessOrEqualTo(capacity, because: "held must not exceed sellable capacity");

        // INVARIANT: DB-level CHECK constraint guarantees no overbooking
        var isOverbooked = await db.IsBucketOverbookedAsync(bucketId);
        isOverbooked.Should().BeFalse(because: "CHECK constraint must prevent overbooking");

        var (held, sold, cap) = await db.GetBucketCountsAsync(bucketId);
        output.WriteLine($"  Final bucket state: held={held}, sold={sold}, capacity={cap}");
        (held + sold).Should().BeLessOrEqualTo(cap);
    }
}

/// <summary>
/// Idempotency tests.
/// </summary>
[Collection("Database")]
public class IdempotencyTests(TestDatabaseFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SameKeyAndFingerprint_ReturnsSameHold()
    {
        var unitId = await db.GetFirstAvailableUnitIdAsync();
        var spikeDb = new SpikeDb(db.DataSource);
        var holdSvc = new HoldService(spikeDb, NullLogger<HoldService>.Instance);
        var key = $"idem-key-{Guid.NewGuid()}";
        var fp = "same-fingerprint";

        var req = new CreateReservedHoldRequest(TestDatabaseFixture.ShowId, [unitId], "actor-1", key, fp);

        var first = await holdSvc.CreateReservedHoldAsync(req);
        first.Status.Should().Be(HoldResultStatus.Created);

        var second = await holdSvc.CreateReservedHoldAsync(req);
        second.Status.Should().Be(HoldResultStatus.IdempotentReplay);
        second.HoldId.Should().Be(first.HoldId, because: "replay must return the same hold ID");

        output.WriteLine($"Idempotent replay: first={first.HoldId}, second={second.HoldId}");
    }

    [Fact]
    public async Task SameKeyDifferentFingerprint_ReturnsConflict()
    {
        var unitId = await db.GetFirstAvailableUnitIdAsync();
        var spikeDb = new SpikeDb(db.DataSource);
        var holdSvc = new HoldService(spikeDb, NullLogger<HoldService>.Instance);
        var key = $"idem-key-conflict-{Guid.NewGuid()}";

        var req1 = new CreateReservedHoldRequest(TestDatabaseFixture.ShowId, [unitId], "actor-2", key, "fingerprint-A");
        var req2 = new CreateReservedHoldRequest(TestDatabaseFixture.ShowId, [unitId], "actor-2", key, "fingerprint-B");

        var first = await holdSvc.CreateReservedHoldAsync(req1);
        first.Status.Should().Be(HoldResultStatus.Created);

        var second = await holdSvc.CreateReservedHoldAsync(req2);
        second.Status.Should().Be(HoldResultStatus.IdempotencyConflict,
            because: "different fingerprint with same key must be rejected as conflict");

        output.WriteLine($"Conflict correctly detected: {second.ErrorMessage}");
    }
}

/// <summary>
/// Payment expiry race tests.
/// </summary>
[Collection("Database")]
public class PaymentRaceTests(TestDatabaseFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task LatePayment_OrderExpired_TransitionsToLateSuccessRefundPending()
    {
        // Arrange: create an order that is already expired (expirySeconds = -1)
        var orderId = await db.CreateTestOrderAsync(null, amountMinor: 500_000, expirySeconds: -1);

        var spikeDb = new SpikeDb(db.DataSource);
        var raceSvc = new PaymentRaceService(spikeDb, NullLogger<PaymentRaceService>.Instance);

        // Act: payment success arrives after expiry
        var result = await raceSvc.ProcessPaymentSuccessAsync(
            orderId,
            providerEventId: $"vnpay-txn-{Guid.NewGuid()}",
            amountMinor: 500_000,
            currency: "VND"
        );

        // Assert
        result.Outcome.Should().Be(PaymentOutcome.LateSuccessRefundPending,
            because: "payment after order expiry must become LateSuccessRefundPending");

        var orderStatus = await db.GetOrderStatusAsync(orderId);
        orderStatus.Should().Be("LATE_SUCCESS_REFUND_PENDING");

        output.WriteLine($"Late payment outcome: {result.Outcome} — {result.Message}");
    }

    [Fact]
    public async Task EarlyPayment_OrderValid_TransitionsToPaid()
    {
        var orderId = await db.CreateTestOrderAsync(null, amountMinor: 300_000, expirySeconds: 3600);

        var spikeDb = new SpikeDb(db.DataSource);
        var raceSvc = new PaymentRaceService(spikeDb, NullLogger<PaymentRaceService>.Instance);

        var result = await raceSvc.ProcessPaymentSuccessAsync(
            orderId, $"vnpay-txn-{Guid.NewGuid()}", 300_000, "VND");

        result.Outcome.Should().Be(PaymentOutcome.Paid);
        var status = await db.GetOrderStatusAsync(orderId);
        status.Should().Be("PAID");
    }

    [Fact]
    public async Task DuplicatePaymentEvent_SecondCallIdempotent()
    {
        var orderId = await db.CreateTestOrderAsync(null, 200_000, expirySeconds: 3600);
        var eventId = $"vnpay-dup-{Guid.NewGuid()}";

        var spikeDb = new SpikeDb(db.DataSource);
        var raceSvc = new PaymentRaceService(spikeDb, NullLogger<PaymentRaceService>.Instance);

        var first = await raceSvc.ProcessPaymentSuccessAsync(orderId, eventId, 200_000, "VND");
        first.Outcome.Should().Be(PaymentOutcome.Paid);

        var second = await raceSvc.ProcessPaymentSuccessAsync(orderId, eventId, 200_000, "VND");
        second.Outcome.Should().Be(PaymentOutcome.DuplicateEvent,
            because: "duplicate provider event ID must be rejected idempotently");

        output.WriteLine($"Duplicate event handled: {second.Outcome}");
    }

    [Fact]
    public async Task AmountMismatch_PaymentRejected()
    {
        var orderId = await db.CreateTestOrderAsync(null, 100_000, expirySeconds: 3600);

        var spikeDb = new SpikeDb(db.DataSource);
        var raceSvc = new PaymentRaceService(spikeDb, NullLogger<PaymentRaceService>.Instance);

        var result = await raceSvc.ProcessPaymentSuccessAsync(
            orderId, $"vnpay-mismatch-{Guid.NewGuid()}", 99_000, "VND");

        result.Outcome.Should().Be(PaymentOutcome.AmountMismatch);
        var status = await db.GetOrderStatusAsync(orderId);
        status.Should().Be("PENDING_PAYMENT", because: "order must not change status on amount mismatch");
    }
}

/// <summary>
/// Post-test invariant verification queries.
/// These run after the concurrency tests to verify DB state.
/// </summary>
[Collection("Database")]
public class InvariantChecks(TestDatabaseFixture db, ITestOutputHelper output) : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task NoActiveHoldWithoutInventoryUnit()
    {
        // Any hold_item for a reserved seat where the unit is not HELD is invalid
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var count = await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, """
            SELECT COUNT(*)
            FROM hold_items hi
            JOIN holds h ON h.id = hi.hold_id
            JOIN inventory_units iu ON iu.id = hi.inventory_unit_id
            WHERE h.status = 'ACTIVE'
              AND h.expires_at > NOW()
              AND iu.status != 'HELD'
            """);

        output.WriteLine($"Active holds with non-HELD units: {count}");
        count.Should().Be(0, because: "all active hold_items must point to HELD inventory units");
    }

    [Fact]
    public async Task NoBucketExceedsCapacity()
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var violators = await Dapper.SqlMapper.QueryAsync(conn,
            "SELECT id, held_quantity, sold_quantity, sellable_capacity FROM inventory_buckets WHERE held_quantity + sold_quantity > sellable_capacity");

        var list = violators.ToList();
        output.WriteLine($"Buckets exceeding capacity: {list.Count}");
        list.Should().BeEmpty(because: "no bucket should ever exceed its sellable_capacity");
    }

    [Fact]
    public async Task NoDuplicateActiveHoldsPerSeat()
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var duplicates = await Dapper.SqlMapper.QueryAsync(conn, """
            SELECT hi.inventory_unit_id, COUNT(*) as active_count
            FROM hold_items hi
            JOIN holds h ON h.id = hi.hold_id
            WHERE h.status = 'ACTIVE' AND h.expires_at > NOW()
              AND hi.inventory_unit_id IS NOT NULL
            GROUP BY hi.inventory_unit_id
            HAVING COUNT(*) > 1
            """);

        var list = duplicates.ToList();
        output.WriteLine($"Seats with multiple active holds: {list.Count}");
        list.Should().BeEmpty(because: "one seat must have at most one active hold");
    }
}

// Shared database collection for sequential fixture sharing
[CollectionDefinition("Database")]
public class DatabaseCollection : ICollectionFixture<TestDatabaseFixture> { }
