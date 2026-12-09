using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Services;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 4 — EventPublishedConsumer integration tests (Postgres thật).
/// Tiêu chí hoàn thành: giả lập EventPublishedIntegrationEvent → xác nhận đúng số lượng
/// InventoryUnit/InventoryBucket khớp layout; gửi lại cùng message lần 2 → không sinh trùng
/// nhờ IInboxRepository dedup.
/// </summary>
[Collection("MapDefinitionDb")]
public class EventPublishedConsumerTests(MapDefinitionTestFixture db, ITestOutputHelper output)
    : IAsyncLifetime
{
    public Task InitializeAsync() => db.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static OutboxMessage CreateMessage(Guid messageId, object payload) => new(
        Id: messageId,
        AggregateType: "event",
        AggregateId: MapDefinitionTestFixture.EventId,
        EventType: CatalogEventTypes.EventPublished,
        PayloadJson: JsonSerializer.Serialize(payload),
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    private Guid _fixtureSnapshotId = Guid.Parse(MapDefinitionTestFixture.MapVersionId);

    private sealed class FixtureShowMaps(MapDefinitionTestFixture fixture, Func<Guid> version) : ICatalogShowMapReader
    {
        public async Task<VenueMapDto?> GetShowMapAsync(Guid showId, CancellationToken cancellationToken = default)
        {
            await using var maps = fixture.CreateMapDb();
            return await new DbMapVersionReader(maps).GetMapAsync(version(), cancellationToken);
        }
    }

    private EventPublishedConsumer CreateConsumer(
        InMemoryInboxRepository inbox,
        InventoryDbContext? database = null,
        IInventoryProvisioningService? provisioning = null)
    {
        var inventoryDb = database ?? db.CreateInventoryDb();
        return new EventPublishedConsumer(
            new FixtureShowMaps(db, () => _fixtureSnapshotId),
            provisioning ?? new InventoryProvisioningService(inventoryDb),
            inbox,
            output.BuildLoggerFor<EventPublishedConsumer>(),
            inventoryDb,
            new DbMapVersionReader(db.CreateMapDb()));
    }

    private static EventPublishedIntegrationEvent CreateEvent() => new(
        EventId: Guid.Parse(MapDefinitionTestFixture.EventId),
        OrganizerId: Guid.NewGuid(),
        Title: "Test Concert",
        StartAt: DateTime.UtcNow.AddDays(7),
        EndAt: DateTime.UtcNow.AddDays(7).AddHours(3),
        Status: "Published",
        TicketTypes:
        [
            new TicketTypePayload(
                TicketTypeId: Guid.Parse(MapDefinitionTestFixture.TtSeatId),
                ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                Name: "VIP Seated",
                Price: 500_000,
                Capacity: 6,
                MinPerOrder: 1,
                MaxPerOrder: 4,
                SeatMapSectionId: Guid.Parse(MapDefinitionTestFixture.SeatedSectionId),
                MapVersionId: Guid.Parse(MapDefinitionTestFixture.MapVersionId),
                SaleStartAt: DateTime.UtcNow.AddDays(-1),
                SaleEndAt: DateTime.UtcNow.AddDays(30)),
            new TicketTypePayload(
                TicketTypeId: Guid.Parse(MapDefinitionTestFixture.TtGaId),
                ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                Name: "GA Fanpit",
                Price: 200_000,
                Capacity: 150,
                MinPerOrder: 2,
                MaxPerOrder: 5,
                SeatMapSectionId: Guid.Parse(MapDefinitionTestFixture.GaSectionId),
                MapVersionId: Guid.Parse(MapDefinitionTestFixture.MapVersionId),
                SaleStartAt: DateTime.UtcNow.AddDays(-1),
                SaleEndAt: DateTime.UtcNow.AddDays(30))
        ],
        OccurredAt: DateTimeOffset.UtcNow);

    [Fact]
    public async Task Handle_EventPublished_ProvisionsSeatsAndGaBucket()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();

        // The assigned snapshot is generated from the live MapDefinition rows and
        // must carry the persisted SeatDefinition IDs, not just a count.
        await using (var mapReaderDb = db.CreateMapDb())
        {
            var snapshot = await new DbMapVersionReader(mapReaderDb)
                .GetMapAsync(Guid.Parse(MapDefinitionTestFixture.MapVersionId));
            var seated = snapshot!.Sections.Single(s =>
                s.Id == Guid.Parse(MapDefinitionTestFixture.SeatedSectionId));
            Assert.All(seated.Rows, row =>
            {
                Assert.True(row.IsGenerated);
                Assert.Equal(row.SeatCount, row.Seats.Count);
                Assert.All(row.Seats, seat => Assert.NotEqual(Guid.Empty, seat.Id));
            });
        }

        await consumer.HandleAsync(CreateMessage(messageId, CreateEvent()), CancellationToken.None);

        // Seated: 2 rows × 3 seats = 6 InventoryUnits
        var unitCount = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(6, unitCount);

        // GA: 1 bucket capacity=150
        var bucket = await db.GetBucketAsync(
            Guid.Parse(MapDefinitionTestFixture.ShowId),
            Guid.Parse(MapDefinitionTestFixture.TtGaId));
        Assert.NotNull(bucket);
        Assert.Equal(150, bucket!.SellableCapacity);

        // Verify unit details and IDs (denormalized from the immutable snapshot)
        await using var inv = db.CreateInventoryDb();
        var seats = await inv.InventoryUnits
            .Where(u => u.ShowId == Guid.Parse(MapDefinitionTestFixture.ShowId))
            .OrderBy(u => u.RowLabel).ThenBy(u => u.SeatNumber)
            .Select(u => new { u.SeatDefinitionId, u.RowLabel, u.SeatNumber, u.Status })
            .ToListAsync();
        Assert.Equal(6, seats.Count);
        Assert.Equal("A", seats[0].RowLabel);
        Assert.Equal("1", seats[0].SeatNumber);
        Assert.All(seats, s => Assert.Equal(Ticketing.Inventory.Domain.Enums.InventoryUnitStatus.Available, s.Status));

        await using var mapDb = db.CreateMapDb();
        var expectedSeatIds = await mapDb.SeatDefinitions
            .Where(seat => seat.IsActive)
            .Where(seat => mapDb.Rows.Any(row => row.Id == seat.RowId
                && row.SectionId == Guid.Parse(MapDefinitionTestFixture.SeatedSectionId)))
            .Select(seat => seat.Id)
            .Order()
            .ToArrayAsync();
        Assert.Equal(expectedSeatIds, seats.Select(s => s.SeatDefinitionId).Order().ToArray());

        // Inbox marked processed
        Assert.True(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Theory]
    [InlineData(150)]
    [InlineData(0)]
    public async Task Handle_SectionBackedGa_UsesTicketCapacity(int safetyLimit)
    {
        await using (var maps = db.CreateMapDb())
        {
            var snapshot = (await new DbMapVersionReader(maps).GetMapAsync(_fixtureSnapshotId))!;
            snapshot = snapshot with
            {
                Sections = snapshot.Sections.Select(section => section.Type == (int)MapSectionType.Ga
                    ? section with { GaCapacity = safetyLimit } : section).ToArray()
            };
            _fixtureSnapshotId = Guid.NewGuid();
            maps.MapVersions.Add(MapVersion.Create(_fixtureSnapshotId, snapshot.VenueId, 2, 1,
                JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), DateTime.UtcNow));
            await maps.SaveChangesAsync();
        }
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var gaTicketTypeId = Guid.NewGuid();
        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: gaTicketTypeId,
                    ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                    Name: "Partial Fanpit",
                    Price: 200_000,
                    Capacity: 120,
                    MinPerOrder: 1,
                    MaxPerOrder: 5,
                    SeatMapSectionId: Guid.Parse(MapDefinitionTestFixture.GaSectionId),
                    MapVersionId: Guid.Parse(MapDefinitionTestFixture.MapVersionId),
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(30))
            ]
        };

        await consumer.HandleAsync(CreateMessage(Guid.NewGuid(), evt), CancellationToken.None);

        var bucket = await db.GetBucketAsync(
            Guid.Parse(MapDefinitionTestFixture.ShowId), gaTicketTypeId);
        Assert.NotNull(bucket);
        Assert.Equal(120, bucket!.SellableCapacity);
    }

    [Fact]
    public async Task Handle_UsesSnapshotWhenLiveLayoutChanges()
    {
        await using (var map = db.CreateMapDb())
        {
            var seatedSectionId = Guid.Parse(MapDefinitionTestFixture.SeatedSectionId);
            var ga = await map.Sections.SingleAsync(s => s.Id == Guid.Parse(MapDefinitionTestFixture.GaSectionId));
            ga.GaCapacity = 1;
            var rowIds = map.Rows.Where(r => r.SectionId == seatedSectionId).Select(r => r.Id);
            var seat = await map.SeatDefinitions
                .Where(s => rowIds.Contains(s.RowId))
                .OrderBy(s => s.SeatNumber)
                .FirstAsync();
            seat.IsActive = false;
            await map.SaveChangesAsync();
        }

        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        await consumer.HandleAsync(CreateMessage(Guid.NewGuid(), CreateEvent()), CancellationToken.None);

        Assert.Equal(6, await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId)));
        var bucket = await db.GetBucketAsync(
            Guid.Parse(MapDefinitionTestFixture.ShowId), Guid.Parse(MapDefinitionTestFixture.TtGaId));
        Assert.Equal(150, bucket!.SellableCapacity);
    }

    [Fact]
    public async Task Handle_ReplaySameMessage_NoDuplicateProvisioning()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();
        var message = CreateMessage(messageId, CreateEvent());

        // Lần 1 — provision đầy đủ
        await consumer.HandleAsync(message, CancellationToken.None);
        var countAfterFirst = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(6, countAfterFirst);

        // Lần 2 — cùng messageId → dedup, không sinh thêm
        await consumer.HandleAsync(message, CancellationToken.None);
        var countAfterReplay = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(6, countAfterReplay);

        // Bucket cũng không nhân đôi
        var buckets = await db.GetBucketAsync(
            Guid.Parse(MapDefinitionTestFixture.ShowId),
            Guid.Parse(MapDefinitionTestFixture.TtGaId));
        Assert.NotNull(buckets);
        Assert.Equal(150, buckets!.SellableCapacity);
    }

    [Fact]
    public async Task Handle_SectionNotFound_ThrowsAndDoesNotMarkProcessed()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();

        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: Guid.NewGuid(),
                    ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                    Name: "Ghost Section",
                    Price: 100_000,
                    Capacity: 10,
                    MinPerOrder: 1,
                    MaxPerOrder: 5,
                    SeatMapSectionId: Guid.NewGuid(), // không tồn tại trong MapDefinition
                     MapVersionId: Guid.Parse(MapDefinitionTestFixture.MapVersionId),
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(30))
            ]
        };

        await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        var count = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(0, count);
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_SeatedCapacityMismatch_DoesNotProvisionOrMarkInbox()
    {
        var inbox = new InMemoryInboxRepository();
        var messageId = Guid.NewGuid();
        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                CreateEvent().TicketTypes[0] with { Capacity = 5 }
            ]
        };

        await Assert.ThrowsAsync<OutboxPermanentException>(() => CreateConsumer(inbox).HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        Assert.Equal(0, await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId)));
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_ProvisioningFailure_RollsBackEarlierTicketsAndInboxMark()
    {
        var inbox = new InMemoryInboxRepository();
        var messageId = Guid.NewGuid();
        var payload = CreateEvent();
        await using var inventoryDb = db.CreateInventoryDb();
        var provisioning = new FailOnSecondProvisioning(new InventoryProvisioningService(inventoryDb));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateConsumer(inbox, inventoryDb, provisioning).HandleAsync(
            CreateMessage(messageId, payload), CancellationToken.None));

        Assert.Equal(2, provisioning.CallCount);
        Assert.Equal(0, await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId)));
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    private sealed class FailOnSecondProvisioning(IInventoryProvisioningService inner)
        : IInventoryProvisioningService
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<int> ProvisionSeatsAsync(
            Guid showId, Guid ticketTypeId, IReadOnlyList<MapSeatLayout> seats, CancellationToken ct = default) =>
            ShouldFail()
                ? Task.FromException<int>(new InvalidOperationException("Synthetic second-ticket failure."))
                : inner.ProvisionSeatsAsync(showId, ticketTypeId, seats, ct);

        public Task<Guid?> ProvisionGaBucketAsync(
            Guid showId, Guid ticketTypeId, int capacity, CancellationToken ct = default) =>
            ShouldFail()
                ? Task.FromException<Guid?>(new InvalidOperationException("Synthetic second-ticket failure."))
                : inner.ProvisionGaBucketAsync(showId, ticketTypeId, capacity, ct);

        private bool ShouldFail() => Interlocked.Increment(ref _callCount) == 2;
    }

    [Fact]
    public async Task Handle_MissingShowMap_IsPermanentAndDoesNotMarkProcessed()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();
        var missingMapVersionId = Guid.NewGuid();
        _fixtureSnapshotId = missingMapVersionId;

        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: Guid.NewGuid(),
                    ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                    Name: "Missing snapshot",
                    Price: 100_000,
                    Capacity: 10,
                    MinPerOrder: 1,
                    MaxPerOrder: 5,
                    SeatMapSectionId: Guid.Parse(MapDefinitionTestFixture.SeatedSectionId),
                    MapVersionId: missingMapVersionId,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(30))
            ]
        };

        var error = await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        Assert.Contains(MapDefinitionTestFixture.ShowId, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId)));
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_InvalidShowMap_IsPermanentAndDoesNotMarkProcessed()
    {
        var invalidMapVersionId = Guid.NewGuid();
        _fixtureSnapshotId = invalidMapVersionId;
        await using (var mapDb = db.CreateMapDb())
        {
            mapDb.MapVersions.Add(MapVersion.Create(
                invalidMapVersionId,
                Guid.Parse(MapDefinitionTestFixture.VenueId),
                2,
                2,
                "{}",
                DateTime.UtcNow));
            await mapDb.SaveChangesAsync();
        }

        var inbox = new InMemoryInboxRepository();
        var messageId = Guid.NewGuid();
        var evt = CreateEvent() with
        {
            TicketTypes = [CreateEvent().TicketTypes[0] with { MapVersionId = invalidMapVersionId }]
        };

        var error = await Assert.ThrowsAsync<OutboxPermanentException>(() => CreateConsumer(inbox).HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        Assert.Contains("no show map", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId)));
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_InvalidLaterTicket_DoesNotProvisionEarlierTicket()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();
        var showId = Guid.Parse(MapDefinitionTestFixture.ShowId);
        var validGaTicketId = Guid.NewGuid();

        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: validGaTicketId,
                    ShowId: showId,
                    Name: "Valid GA",
                    Price: 50_000,
                    Capacity: 10,
                    MinPerOrder: 1,
                    MaxPerOrder: 5,
                    SeatMapSectionId: null,
                    MapVersionId: null,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(1)),
                new TicketTypePayload(
                    TicketTypeId: Guid.NewGuid(),
                    ShowId: showId,
                    Name: "Invalid reserved",
                    Price: 100_000,
                    Capacity: 10,
                    MinPerOrder: 1,
                    MaxPerOrder: 5,
                    SeatMapSectionId: Guid.Parse(MapDefinitionTestFixture.SeatedSectionId),
                    MapVersionId: null,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(1))
            ]
        };

        await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        await using var inv = db.CreateInventoryDb();
        Assert.Equal(0, await inv.InventoryBuckets.CountAsync(b => b.ShowId == showId));
        Assert.Equal(0, await inv.InventoryUnits.CountAsync(u => u.ShowId == showId));
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_TicketTypeWithoutSection_ProvisionsGaBucketFromPayloadCapacity()
    {
        // F13 fix: TT không có seat map (GA/online theo ngữ nghĩa Catalog) phải được
        // provision bucket GA trực tiếp từ Capacity của payload — trước đây bị skip
        // khiến mọi hold trên TT này fail InventoryUnavailable.
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var gaTicketTypeId = Guid.NewGuid();

        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: gaTicketTypeId,
                    ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                    Name: "Online Only",
                    Price: 50_000,
                    Capacity: 100,
                    MinPerOrder: 1,
                    MaxPerOrder: 10,
                    SeatMapSectionId: null, // GA/online — không có seat map
                     MapVersionId: null,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(30))
            ]
        };

        await consumer.HandleAsync(
            CreateMessage(Guid.NewGuid(), evt), CancellationToken.None);

        // Không sinh InventoryUnit (không có ghế), NHƯNG bucket GA được tạo đúng capacity
        var count = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(0, count);

        var bucket = await db.GetBucketAsync(
            Guid.Parse(MapDefinitionTestFixture.ShowId),
            gaTicketTypeId);
        Assert.NotNull(bucket);
        Assert.Equal(100, bucket!.SellableCapacity);
    }

    [Fact]
    public async Task Handle_TicketTypeWithoutSection_ZeroCapacity_ThrowsAndDoesNotMarkProcessed()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();

        var evt = CreateEvent() with
        {
            TicketTypes =
            [
                new TicketTypePayload(
                    TicketTypeId: Guid.NewGuid(),
                    ShowId: Guid.Parse(MapDefinitionTestFixture.ShowId),
                    Name: "Broken Zero Capacity",
                    Price: 50_000,
                    Capacity: 0,
                    MinPerOrder: 1,
                    MaxPerOrder: 10,
                    SeatMapSectionId: null,
                    MapVersionId: null,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(30))
            ]
        };

        await Assert.ThrowsAsync<OutboxPermanentException>(() => consumer.HandleAsync(
            CreateMessage(messageId, evt), CancellationToken.None));

        await using var inv = db.CreateInventoryDb();
        var bucketCount = await inv.InventoryBuckets
            .CountAsync(b => b.ShowId == Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(0, bucketCount);
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_ConcurrentSameMessage_NoDuplicateProvisioning()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = CreateConsumer(inbox);
        var messageId = Guid.NewGuid();
        var message = CreateMessage(messageId, CreateEvent());
        var results = new System.Collections.Concurrent.ConcurrentBag<(bool? hasError, string? error)>();

        // N contenders cùng dispatch 1 message y hệt tại cùng thời điểm
        var tasks = Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            try
            {
                // Mỗi contender dùng consumer riêng (cùng inbox — InMemoryInboxRepository
                // dùng ConcurrentDictionary, thread-safe) để mô phỏng N dispatcher cùng lúc
                await CreateConsumer(inbox).HandleAsync(message, CancellationToken.None);
                results.Add((false, null));
            }
            catch (Exception ex)
            {
                results.Add((true, ex.Message));
            }
        }));

        await Task.WhenAll(tasks);

        // Chỉ 1 lần provisioning thành công (6 units); các contender còn lại no-op
        var count = await db.CountInventoryUnitsAsync(Guid.Parse(MapDefinitionTestFixture.ShowId));
        Assert.Equal(6, count);

        // Không contender nào throw (InMemoryInboxRepository.IsProcessedAsync thread-safe,
        // unique index defense-in-depth cho provisioning)
        var errors = results.Where(r => r.hasError == true).ToList();
        Assert.Empty(errors);
    }
}

/// <summary>Logger stub cho consumer (ITestOutputHelper → ILogger).</summary>
public static class TestLoggerExtensions
{
    public static Microsoft.Extensions.Logging.ILogger<T> BuildLoggerFor<T>(this ITestOutputHelper output) =>
        new TestLogger<T>(output);

    private sealed class TestLogger<T>(ITestOutputHelper output)
        : Microsoft.Extensions.Logging.ILogger<T>, IDisposable
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => this;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            output.WriteLine($"[{logLevel}] {formatter(state, exception)}");
        }
        public void Dispose() { }
    }
}

[CollectionDefinition("MapDefinitionDb")]
public class MapDefinitionDbCollection : ICollectionFixture<MapDefinitionTestFixture> { }
