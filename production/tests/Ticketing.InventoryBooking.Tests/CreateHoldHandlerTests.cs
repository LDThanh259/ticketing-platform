using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 3 — CreateHoldHandler integration tests (Postgres thật, transaction xuyên module ADR-006).
/// </summary>
[Collection("BookingDb")]
public class CreateHoldHandlerTests(BookingTestFixture db, ITestOutputHelper output)
    : IAsyncLifetime
{
    public async Task InitializeAsync() => await db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static FakeCatalogTicketTypeReader CreateReader(DateTime? salesEndAt = null) =>
        new([
            new TicketTypeValidationDto(
                TicketTypeId: Guid.Parse(BookingTestFixture.TtSeatId),
                ShowId: Guid.Parse(BookingTestFixture.ShowId),
                Name: "VIP Seat",
                Price: 500_000,
                Currency: CurrencyCatalog.DefaultCode,
                MinPerOrder: 1,
                MaxPerOrder: 4,
                IsActive: true,
                SalesStartAt: DateTime.UtcNow.AddDays(-1),
                SalesEndAt: salesEndAt ?? DateTime.UtcNow.AddDays(30),
                IsOnSale: true),
            new TicketTypeValidationDto(
                TicketTypeId: Guid.Parse(BookingTestFixture.TtGaId),
                ShowId: Guid.Parse(BookingTestFixture.ShowId),
                Name: "GA",
                Price: 200_000,
                Currency: CurrencyCatalog.DefaultCode,
                MinPerOrder: 2,
                MaxPerOrder: 5,
                IsActive: true,
                SalesStartAt: DateTime.UtcNow.AddDays(-1),
                SalesEndAt: salesEndAt ?? DateTime.UtcNow.AddDays(30),
                IsOnSale: true),
        ]);

    /// <summary>
    /// Tạo handler dùng CHUNG 1 InventoryDbContext cho Inventory service + metadata reader (mirror DI Scoped).
    /// Handler và BookingIdempotencyStore phải dùng CHUNG đúng một ICrossModuleUnitOfWork —
    /// nếu tách, store sẽ chạy advisory lock trên connection/transaction khác với transaction
    /// ghi Hold và idempotency sẽ không cùng commit với resource.
    /// </summary>
    private CreateHoldHandler CreateHandlerSharedContext(
        Ticketing.Inventory.Infrastructure.Persistence.InventoryDbContext inv,
        Ticketing.Booking.Infrastructure.Persistence.BookingDbContext bk)
    {
        var uow = db.CreateUow();
        return new CreateHoldHandler(
            uow,
            new InventoryReservationService(inv, new NullAvailabilityNotifier(), uow),
            CreateReader(),
            new FakeShowAccessibilityChecker(),
            new InventoryItemMetadataReader(inv, uow),
            bk,
            new BookingIdempotencyStore(uow),
            NullLogger<CreateHoldHandler>.Instance);
    }

    [Fact]
    public async Task CreateHold_SeatsAndGa_Succeeds()
    {
        var (u1, u2, bucketId) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var handler = CreateHandlerSharedContext(inv, bk);

        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [new SeatHoldRequest(u1), new SeatHoldRequest(u2)],
                GaItems: [new GaHoldRequest(bucketId, 3)]),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.NotNull(result.HoldId);

        // Verify hold + items persisted
        await using var verifyBk = db.CreateBookingDb();
        var hold = await verifyBk.Holds
            .Include(h => h.Items)
            .FirstAsync(h => h.Id == result.HoldId);
        Assert.Equal(HoldStatus.Active, hold.Status);
        Assert.Equal(3, hold.Items.Count); // 2 seats + 1 GA

        // Verify inventory state
        await using var verifyInv = db.CreateInventoryDb();
        var heldSeats = await verifyInv.InventoryUnits
            .CountAsync(u => u.ActiveHoldId == result.HoldId && u.Status == InventoryUnitStatus.Held);
        Assert.Equal(2, heldSeats);
        var bucket = await verifyInv.InventoryBuckets.FirstAsync(b => b.Id == bucketId);
        Assert.Equal(3, bucket.HeldQuantity);
    }

    [Fact]
    public async Task CreateHold_DuplicateSeat_Rejected()
    {
        var (u1, _, _) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var handler = CreateHandlerSharedContext(inv, bk);

        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [new SeatHoldRequest(u1), new SeatHoldRequest(u1)],
                GaItems: []),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.DuplicateSeatInRequest, result.ErrorCode);
    }

    [Fact]
    public async Task CreateHold_GaQuantityOutOfRange_Rejected()
    {
        var (_, _, bucketId) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var handler = CreateHandlerSharedContext(inv, bk);

        // GA MinPerOrder=2, MaxPerOrder=5 → qty=1 invalid
        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [],
                GaItems: [new GaHoldRequest(bucketId, 1)]),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.OrderQuantityOutOfRange, result.ErrorCode);

        // No inventory held
        await using var verifyInv = db.CreateInventoryDb();
        var bucket = await verifyInv.InventoryBuckets.FirstAsync(b => b.Id == bucketId);
        Assert.Equal(0, bucket.HeldQuantity);
    }

    [Fact]
    public async Task CreateHold_AfterSaleEnd_RejectedBeforeInventoryHold()
    {
        var (u1, _, bucketId) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var uow = db.CreateUow();
        var handler = new CreateHoldHandler(
            uow,
            new InventoryReservationService(inv, new NullAvailabilityNotifier(), uow),
            CreateReader(DateTime.UtcNow.AddMinutes(-1)),
            new FakeShowAccessibilityChecker(),
            new InventoryItemMetadataReader(inv, uow),
            bk,
            new BookingIdempotencyStore(uow),
            NullLogger<CreateHoldHandler>.Instance);

        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [new SeatHoldRequest(u1)],
                GaItems: [new GaHoldRequest(bucketId, 2)]),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.TicketTypeNotActive, result.ErrorCode);

        await using var verifyInv = db.CreateInventoryDb();
        Assert.Equal(InventoryUnitStatus.Available, await verifyInv.InventoryUnits.Where(u => u.Id == u1).Select(u => u.Status).FirstAsync());
        Assert.Equal(0, await verifyInv.InventoryBuckets.Where(b => b.Id == bucketId).Select(b => b.HeldQuantity).FirstAsync());
    }

    [Fact]
    public async Task CreateHold_ClosedShow_RejectedBeforeInventoryHold()
    {
        var (u1, _, bucketId) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var uow = db.CreateUow();
        var handler = new CreateHoldHandler(
            uow,
            new InventoryReservationService(inv, new NullAvailabilityNotifier(), uow),
            CreateReader(),
            new FakeShowAccessibilityChecker(false),
            new InventoryItemMetadataReader(inv, uow),
            bk,
            new BookingIdempotencyStore(uow),
            NullLogger<CreateHoldHandler>.Instance);

        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [new SeatHoldRequest(u1)],
                GaItems: [new GaHoldRequest(bucketId, 2)]),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.TicketTypeNotActive, result.ErrorCode);
        await using var verifyInv = db.CreateInventoryDb();
        Assert.Equal(InventoryUnitStatus.Available, await verifyInv.InventoryUnits
            .Where(u => u.Id == u1).Select(u => u.Status).FirstAsync());
        Assert.Equal(0, await verifyInv.InventoryBuckets
            .Where(b => b.Id == bucketId).Select(b => b.HeldQuantity).FirstAsync());
    }

    [Fact]
    public async Task CreateHold_ConcurrentSameSeat_OnlyOneSucceeds()
    {
        var (u1, _, _) = await db.GetSeedIdsAsync();
        var results = new ConcurrentBag<CreateHoldResult>();
        const int concurrency = 20; // 20 contenders × 1 UoW connection = 20 ≤ 100 max_connections

        var tasks = Enumerable.Range(0, concurrency).Select(i => Task.Run(async () =>
        {
            await using var inv = db.CreateInventoryDb();
            await using var bk = db.CreateBookingDb();
            var handler = CreateHandlerSharedContext(inv, bk);
            var result = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: []),
                actorId: Guid.NewGuid(),
                CancellationToken.None);
            results.Add(result);
        }));

        await Task.WhenAll(tasks);

        var succeeded = results.Count(r => r.Success);
        output.WriteLine($"Concurrent same-seat: succeeded={succeeded}/{concurrency}");
        Assert.Equal(1, succeeded);

        // Verify exactly one active hold for this seat
        await using var verify = db.CreateBookingDb();
        var activeHolds = await verify.Holds.CountAsync(h =>
            h.Status == HoldStatus.Active
            && h.Items.Any(i => i.InventoryUnitId == u1));
        Assert.Equal(1, activeHolds);
    }

    [Fact]
    public async Task CreateHold_EnforcesOneLiveHoldAndTenTotalTicketsPerActorPerShow()
    {
        var actorId = Guid.NewGuid();
        Guid[] seats;
        Guid bucketId;
        await using (var inv = db.CreateInventoryDb())
        {
            seats = await inv.InventoryUnits.Where(u => u.ShowId == Guid.Parse(BookingTestFixture.ShowId))
                .OrderBy(u => u.SeatNumber).Select(u => u.Id).Take(6).ToArrayAsync();
            bucketId = await inv.InventoryBuckets.Where(b => b.ShowId == Guid.Parse(BookingTestFixture.ShowId))
                .Select(b => b.Id).SingleAsync();
        }

        async Task<CreateHoldResult> CreateAsync(Guid[] selectedSeats, int gaQuantity = 0)
        {
            await using var inv = db.CreateInventoryDb();
            await using var bk = db.CreateBookingDb();
            return await CreateHandlerSharedContext(inv, bk).HandleAsync(
                new CreateHoldRequest(Guid.Parse(BookingTestFixture.ShowId),
                    selectedSeats.Select(id => new SeatHoldRequest(id)).ToArray(),
                    gaQuantity == 0 ? [] : [new GaHoldRequest(bucketId, gaQuantity)]),
                actorId, CancellationToken.None);
        }

        async Task MarkPaidAsync(Guid holdId)
        {
            await using var bk = db.CreateBookingDb();
            var hold = await bk.Holds.SingleAsync(h => h.Id == holdId);
            hold.Status = HoldStatus.Converted;
            bk.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
            {
                Id = Guid.NewGuid(), HoldId = holdId, ActorId = actorId,
                Status = OrderStatus.Paid, AmountMinor = 1, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow
            }));
            await bk.SaveChangesAsync();
        }

        var first = await CreateAsync(seats[..4], gaQuantity: 5);
        Assert.True(first.Success, first.ErrorMessage);
        var secondWhileActive = await CreateAsync([seats[4]]);
        Assert.Equal(BookingErrorCode.ActiveHoldExists, secondWhileActive.ErrorCode);
        await MarkPaidAsync(first.HoldId!.Value);

        var second = await CreateAsync([seats[4]]);
        Assert.True(second.Success, second.ErrorMessage); // 9 paid + 1 held = the 10 ticket per-show limit.
        await MarkPaidAsync(second.HoldId!.Value);

        var overLimit = await CreateAsync([seats[5]]);
        Assert.Equal(BookingErrorCode.OrderQuantityOutOfRange, overLimit.ErrorCode);

        await using (var bk = db.CreateBookingDb())
        {
            await bk.Orders.ExecuteUpdateAsync(setters => setters.SetProperty(order => order.Status, OrderStatus.Refunded));
        }
        var afterRefund = await CreateAsync([], gaQuantity: 5);
        Assert.True(afterRefund.Success); // Refunded tickets no longer consume the per-show limit.
    }

    [Fact]
    public async Task CreateHold_SeatUnavailable_NoPartialHold()
    {
        var (u1, u2, _) = await db.GetSeedIdsAsync();

        // Block u1 first — dùng shared context, dispose sau
        CreateHoldResult blockResult;
        await using (var blockInv = db.CreateInventoryDb())
        await using (var blockBk = db.CreateBookingDb())
        {
            var blocker = CreateHandlerSharedContext(blockInv, blockBk);
            blockResult = await blocker.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: []),
                actorId: Guid.NewGuid(),
                CancellationToken.None);
        }
        Assert.True(blockResult.Success);

        // Try to hold u1 + u2 — must fail all-or-nothing
        CreateHoldResult result;
        await using (var inv2 = db.CreateInventoryDb())
        await using (var bk2 = db.CreateBookingDb())
        {
            var handler = CreateHandlerSharedContext(inv2, bk2);
            result = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1), new SeatHoldRequest(u2)],
                    GaItems: []),
                actorId: Guid.NewGuid(),
                CancellationToken.None);
        }

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.InventoryUnavailable, result.ErrorCode);

        // u2 must remain Available (no partial hold)
        await using var inv = db.CreateInventoryDb();
        var u2Status = await inv.InventoryUnits
            .Where(u => u.Id == u2)
            .Select(u => u.Status)
            .FirstAsync();
        Assert.Equal(InventoryUnitStatus.Available, u2Status);
    }

    [Fact]
    public async Task CreateHold_GaQuantityAboveMaxPerOrder_Rejected()
    {
        var (_, _, bucketId) = await db.GetSeedIdsAsync();

        await using var inv = db.CreateInventoryDb();
        await using var bk = db.CreateBookingDb();
        var handler = CreateHandlerSharedContext(inv, bk);

        // GA MaxPerOrder=5 → qty=6 invalid
        var result = await handler.HandleAsync(
            new CreateHoldRequest(
                Guid.Parse(BookingTestFixture.ShowId),
                Seats: [],
                GaItems: [new GaHoldRequest(bucketId, 6)]),
            actorId: Guid.NewGuid(),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(BookingErrorCode.OrderQuantityOutOfRange, result.ErrorCode);

        // No inventory held
        await using var verifyInv = db.CreateInventoryDb();
        var bucket = await verifyInv.InventoryBuckets.FirstAsync(b => b.Id == bucketId);
        Assert.Equal(0, bucket.HeldQuantity);
    }

    [Fact]
    public async Task CreateHold_SameIdempotencyKey_SecondRequestReplaysSameHold()
    {
        var (u1, _, _) = await db.GetSeedIdsAsync();
        var actorId = Guid.NewGuid();
        var idemKey = $"idem-{Guid.NewGuid()}";
        var fingerprint = "fp-1";

        CreateHoldResult first, second;
        await using (var inv1 = db.CreateInventoryDb())
        await using (var bk1 = db.CreateBookingDb())
        {
            var handler = CreateHandlerSharedContext(inv1, bk1);
            first = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: [],
                    IdempotencyKey: idemKey,
                    RequestFingerprint: fingerprint),
                actorId,
                CancellationToken.None);
        }

        await using (var inv2 = db.CreateInventoryDb())
        await using (var bk2 = db.CreateBookingDb())
        {
            var handler = CreateHandlerSharedContext(inv2, bk2);
            second = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: [],
                    IdempotencyKey: idemKey,
                    RequestFingerprint: fingerprint),
                actorId,
                CancellationToken.None);
        }

        Assert.True(first.Success, first.ErrorMessage);
        Assert.True(second.Success, second.ErrorMessage);
        Assert.True(second.IdempotentReplay, "second request should be an idempotent replay");
        Assert.Equal(first.HoldId, second.HoldId);

        // Only ONE hold exists for this seat
        await using var verify = db.CreateBookingDb();
        var holdCount = await verify.Holds.CountAsync(h =>
            h.Status == HoldStatus.Active
            && h.Items.Any(i => i.InventoryUnitId == u1));
        Assert.Equal(1, holdCount);

        // Seat held by exactly one hold (the first)
        await using var verifyInv = db.CreateInventoryDb();
        var activeHoldIds = await verifyInv.InventoryUnits
            .Where(u => u.Id == u1 && u.Status == InventoryUnitStatus.Held)
            .Select(u => u.ActiveHoldId)
            .ToListAsync();
        Assert.Single(activeHoldIds);
        Assert.Equal(first.HoldId, activeHoldIds[0]);
    }

    [Fact]
    public async Task CreateHold_SameIdempotencyKeyDifferentFingerprint_Rejected()
    {
        var (u1, _, _) = await db.GetSeedIdsAsync();
        var actorId = Guid.NewGuid();
        var idemKey = $"idem-{Guid.NewGuid()}";

        CreateHoldResult first;
        await using (var inv1 = db.CreateInventoryDb())
        await using (var bk1 = db.CreateBookingDb())
        {
            var handler = CreateHandlerSharedContext(inv1, bk1);
            first = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: [],
                    IdempotencyKey: idemKey,
                    RequestFingerprint: "fp-1"),
                actorId,
                CancellationToken.None);
        }
        Assert.True(first.Success, first.ErrorMessage);

        // Same key, DIFFERENT fingerprint → reject
        await using (var inv2 = db.CreateInventoryDb())
        await using (var bk2 = db.CreateBookingDb())
        {
            var handler = CreateHandlerSharedContext(inv2, bk2);
            var second = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: [],
                    IdempotencyKey: idemKey,
                    RequestFingerprint: "fp-2"),
                actorId,
                CancellationToken.None);

            Assert.False(second.Success);
            Assert.Equal(BookingErrorCode.IdempotencyKeyReused, second.ErrorCode);
        }

        // Still only one hold
        await using var verify = db.CreateBookingDb();
        var holdCount = await verify.Holds.CountAsync(h =>
            h.Status == HoldStatus.Active
            && h.Items.Any(i => i.InventoryUnitId == u1));
        Assert.Equal(1, holdCount);
    }

    [Fact]
    public async Task CreateHold_ConcurrentSameIdempotencyKey_OnlyOneHoldCreated()
    {
        var (u1, _, _) = await db.GetSeedIdsAsync();
        var actorId = Guid.NewGuid();
        var idemKey = $"idem-concurrent-{Guid.NewGuid()}";
        var fingerprint = "fp-same";
        var results = new ConcurrentBag<CreateHoldResult>();

        var tasks = Enumerable.Range(0, 10).Select(i => Task.Run(async () =>
        {
            await using var inv = db.CreateInventoryDb();
            await using var bk = db.CreateBookingDb();
            var handler = CreateHandlerSharedContext(inv, bk);
            var result = await handler.HandleAsync(
                new CreateHoldRequest(
                    Guid.Parse(BookingTestFixture.ShowId),
                    Seats: [new SeatHoldRequest(u1)],
                    GaItems: [],
                    IdempotencyKey: idemKey,
                    RequestFingerprint: fingerprint),
                actorId,
                CancellationToken.None);
            results.Add(result);
        }));

        await Task.WhenAll(tasks);

        var succeeded = results.Count(r => r.Success);
        output.WriteLine($"Concurrent same-idem-key: succeeded={succeeded}/10");

        // INVARIANT: exactly one success (replays count as success, but the FIRST creates the hold;
        // concurrent same key → one wins the FOR UPDATE lock, others see Processing → fail
        // OR see Completed after commit → replay). Either way: only ONE Hold row.
        Assert.True(succeeded >= 1, "at least one request must succeed");

        // Exactly one Hold exists
        await using var verify = db.CreateBookingDb();
        var holdCount = await verify.Holds.CountAsync(h =>
            h.Status == HoldStatus.Active
            && h.Items.Any(i => i.InventoryUnitId == u1));
        Assert.Equal(1, holdCount);

        // All successful results share the SAME HoldId
        var successHoldIds = results.Where(r => r.Success).Select(r => r.HoldId).Distinct().ToList();
        Assert.Single(successHoldIds);
    }
}

[CollectionDefinition("BookingDb")]
public class BookingDbCollection : ICollectionFixture<BookingTestFixture> { }
