using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Domain;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Identity.Infrastructure;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Options;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.MapDefinition.Api;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;
using Ticketing.Catalog.Infrastructure.Services;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

/// <summary>
/// These tests intentionally use separate DbContexts and a real PostgreSQL row
/// lock. They are the release evidence for Catalog mutation races; they skip
/// only when the test database is not configured.
/// </summary>
[Collection("CatalogPostgresSchemas")]
public sealed class CatalogPostgresRaceTests
{
    private static readonly Guid Organizer = Guid.NewGuid();
    private static readonly Guid Organization = Guid.NewGuid();

    [CatalogPostgresFact]
    public async Task ImportAudit_PublishThenProvision_ResolvesMissingGaBucket()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        await using var db = fixture.CreateContext();
        await using var inventory = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(fixture.ConnectionString).Options);
        await inventory.Database.MigrateAsync();
        var ev = await fixture.SeedAsync(includeTicket: true, offline: true);
        var show = Assert.Single(ev.Shows);
        var ticket = Assert.Single(show.TicketTypes);
        var versions = new StubMapVersionReader();
        var maps = new Catalog.Application.ShowMapService(db, versions);
        var map = new VenueMapDto(fixture.VenueId, null, 0, null, 1,
            [new MapSectionDto(Guid.NewGuid(), "GA", 0, null, null, 10, 0, [])]);
        await maps.SaveAsync(show.Id, 0, map, Organizer, Organization, default);
        var outbox = new InMemoryOutboxRepository();
        var submit = new SubmitEventCommandHandler(new CatalogRepository(db), outbox,
            new CatalogOptions { AutoApproveEvents = true }, versions, StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        await submit.HandleAsync(new SubmitEventCommand(ev.Id, Organizer, Organization));
        var audit = new Catalog.Application.Queries.ImportInventoryQuery(db);
        Assert.Contains("missing_bucket", Assert.Single((await audit.ReadAsync(ev.Id, null, default)).Rows).Issues);
        var message = Assert.Single(await outbox.ClaimPendingAsync(10));
        var consumer = new EventPublishedConsumer(new CatalogShowMapReader(maps),
            new InventoryProvisioningService(inventory), new InMemoryInboxRepository(),
            NullLogger<EventPublishedConsumer>.Instance, inventory);
        await consumer.HandleAsync(message, default);
        await consumer.HandleAsync(message, default);
        var row = Assert.Single((await audit.ReadAsync(ev.Id, null, default)).Rows);
        Assert.Empty(row.Issues);
        Assert.Equal(ticket.Id, row.TicketTypeId);
        Assert.Equal(ticket.Capacity, row.BucketCapacity);
        Assert.Single(await inventory.InventoryBuckets.ToListAsync());
    }

    [CatalogPostgresFact]
    public async Task ImportAudit_DistinguishesMissingWrongAndSoldOutBuckets()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        await using var db = fixture.CreateContext();
        var start = DateTime.UtcNow.AddDays(2);
        var ev = Application.PublicEventSearchTests.NewOrderingEvent(
            "Audit", start, start.AddHours(2), null, start, start.AddHours(2), ShowStatus.Scheduled, Organization);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE inventory_buckets ("Id" uuid, "TicketTypeId" uuid, "ShowId" uuid,
                "SellableCapacity" int, "HeldQuantity" int, "SoldQuantity" int);
            CREATE TABLE inventory_units ("ShowId" uuid, "TicketTypeId" uuid, "SeatDefinitionId" uuid);
            UPDATE ticket_types SET "SalesMode"='GeneralAdmission';
            """);
        var query = new Catalog.Application.Queries.ImportInventoryQuery(db);
        var missing = Assert.Single((await query.ReadAsync(ev.Id, null, default)).Rows);
        Assert.Contains("missing_bucket", missing.Issues);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO inventory_buckets SELECT gen_random_uuid(),"Id","ShowId",1,0,0 FROM ticket_types
            """);
        Assert.Contains("bucket_capacity", Assert.Single((await query.ReadAsync(null, null, default)).Rows).Issues);
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE inventory_buckets SET "SellableCapacity"=50,"SoldQuantity"=50
            """);
        Assert.Empty(Assert.Single((await query.ReadAsync(null, null, default)).Rows).Issues);
        Assert.Empty((await query.ReadAsync(null, ev.Id, default)).Rows);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO show_maps ("ShowId","SnapshotJson","CreatedAt","UpdatedAt")
                SELECT "Id",jsonb_build_object('sections',jsonb_build_array()),now(),now() FROM shows;
            INSERT INTO show_map_sections ("ShowId","SectionId","Name","Type","GaCapacity")
                SELECT "Id",gen_random_uuid(),'Zone','Ga',50 FROM shows;
            UPDATE ticket_types SET "SalesMode"='Mapped',"SeatMapSectionId"=(SELECT "SectionId" FROM show_map_sections);
            """);
        Assert.Equal(0, (await query.ReadAsync(ev.Id, null, default)).IssueRows);
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM inventory_buckets;
            UPDATE show_map_sections SET "Type"='Seated',"GaCapacity"=NULL;
            INSERT INTO show_map_seats ("ShowId","SectionId","SeatId","RowLabel","SeatNumber","IsActive")
                SELECT "ShowId","SectionId",gen_random_uuid(),'A',n::text,true
                FROM show_map_sections CROSS JOIN generate_series(1,50) n;
            INSERT INTO ticket_type_seat_allocations ("ShowId","SectionId","SeatDefinitionId","TicketTypeId")
                SELECT "ShowId","SectionId","SeatId",(SELECT "Id" FROM ticket_types) FROM show_map_seats;
            INSERT INTO inventory_units SELECT "ShowId","TicketTypeId","SeatDefinitionId" FROM ticket_type_seat_allocations;
            """);
        Assert.Equal(0, (await query.ReadAsync(ev.Id, null, default)).IssueRows);
        await db.Database.ExecuteSqlRawAsync("UPDATE inventory_units SET \"SeatDefinitionId\"=gen_random_uuid()");
        Assert.Contains("seat_inventory", Assert.Single((await query.ReadAsync(ev.Id, null, default)).Rows).Issues);
    }

    [CatalogPostgresFact]
    public async Task PublicSearch_LivePriorityAndEndTimeAreOrderedInPostgresBeforePaging()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        await using var db = fixture.CreateContext();
        var now = DateTime.UtcNow;
        var sooner = Application.PublicEventSearchTests.NewOrderingEvent(
            "Live sooner", now.AddHours(-2), now.AddHours(3), null,
            now.AddHours(-1), now.AddHours(2), ShowStatus.Ongoing, Organization);
        var later = Application.PublicEventSearchTests.NewOrderingEvent(
            "Live later", now.AddHours(-1), now.AddHours(4), null,
            now.AddHours(-1), now.AddMinutes(10), ShowStatus.Ongoing, Organization);
        var upcoming = Application.PublicEventSearchTests.NewOrderingEvent(
            "Upcoming", now.AddDays(1), now.AddDays(2), null,
            now.AddDays(1), now.AddDays(2), ShowStatus.Scheduled, Organization);
        db.Events.AddRange(upcoming, later, sooner);
        await db.SaveChangesAsync();
        var repository = new CatalogRepository(db);
        foreach (var sort in new string?[] { null, "trending" })
        {
            var filter = new Ticketing.Catalog.Application.Queries.PublicEventFilter { PageSize = 1, Sort = sort };
            var first = await repository.SearchPublicEventsAsync(filter);
            var second = await repository.SearchPublicEventsAsync(filter with { Page = 2 });
            var third = await repository.SearchPublicEventsAsync(filter with { Page = 3 });
            Assert.Equal(sooner.Id, Assert.Single(first.Items).Id);
            Assert.Equal(later.Id, Assert.Single(second.Items).Id);
            Assert.Equal(upcoming.Id, Assert.Single(third.Items).Id);
        }
    }

    [CatalogPostgresFact]
    public async Task PublicSearch_LifecycleGroupsAndNextShowAreOrderedInPostgresBeforePaging()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        await using var db = fixture.CreateContext();
        var expected = Application.PublicEventSearchTests.NewLifecycleOrderingEvents(DateTime.UtcNow, Organization);
        db.Events.AddRange(expected.Reverse());
        await db.SaveChangesAsync();
        var repository = new CatalogRepository(db);
        foreach (var sort in new string?[] { null, "trending" })
        {
            var ids = new List<Guid>();
            for (var page = 1; page <= expected.Length; page++)
            {
                var result = await repository.SearchPublicEventsAsync(
                    new Ticketing.Catalog.Application.Queries.PublicEventFilter { Page = page, PageSize = 1, Sort = sort });
                ids.Add(Assert.Single(result.Items).Id);
            }
            Assert.Equal(expected.Select(e => e.Id), ids);
        }
    }

    [CatalogPostgresFact]
    public async Task CreateTicketAndSubmit_AreSerializedAndDoNotLoseTheWinningState()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true);
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var first = new CatalogRepository(firstDb);
        var second = new CatalogRepository(secondDb);
        var create = new CreateTicketTypeCommandHandler(
            first, new StubMapVersionReader(), new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var submitOutbox = new FakeOutboxRepository();
        var submitEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSubmit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        submitOutbox.BeforeWriteAsync = _ =>
        {
            submitEntered.TrySetResult();
            return releaseSubmit.Task;
        };
        var submit = new SubmitEventCommandHandler(
            second, submitOutbox, new CatalogOptions { AutoApproveEvents = true },
            new StubMapVersionReader(), StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);

        var submitTask = submit.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        await submitEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var createTask = create.HandleAsync(new CreateTicketTypeCommand(
            aggregate.Shows[0].Id, Organizer, null, "Raced GA", 10m, 5, 1, 5,
            null, null, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), Organization));
        releaseSubmit.TrySetResult();

        var results = await CaptureAsync(createTask, submitTask);
        await using var verifyDb = fixture.CreateContext();
        var saved = await verifyDb.Events.AsNoTracking()
            .Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .SingleAsync(e => e.Id == aggregate.Id);
        Assert.Contains(results, r => r.Succeeded);
        Assert.All(results.Where(r => !r.Succeeded), r =>
            Assert.True(r.FailedWith is ConflictException or InvalidOperationException or ValidationException));
        Assert.True(saved.Status is EventStatus.Published or EventStatus.Draft or EventStatus.PendingReview);
        if (saved.Status == EventStatus.Published)
            Assert.Contains(saved.Shows[0].TicketTypes.Count, new[] { 1, 2 });
        else
            Assert.Single(saved.Shows[0].TicketTypes);

        // Winner thay đổi theo thứ tự khoá, nhưng trạng thái cuối và outbox thì
        // không được lệch nhau: Published <=> đúng một EventPublished khớp DB.
        var published = submitOutbox.Written
            .Where(w => w.EventType == CatalogEventTypes.EventPublished)
            .ToList();
        Assert.Equal(saved.Status == EventStatus.Published, published.Count == 1);
        if (published.Count == 1)
        {
            var payload = Assert.IsType<EventPublishedIntegrationEvent>(published[0].Payload);
            var storedIds = saved.Shows.SelectMany(s => s.TicketTypes)
                .Select(t => t.Id).OrderBy(id => id).ToArray();
            var payloadIds = payload.TicketTypes.Select(t => t.TicketTypeId)
                .OrderBy(id => id).ToArray();
            Assert.Equal(storedIds, payloadIds);
        }
    }

    [CatalogPostgresFact]
    public async Task UpdateVenueAndSubmit_PreserveEventVenueSnapshot()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var mapReader = new StubMapVersionReader();
        var versionId = Guid.NewGuid();
        mapReader.Seed(versionId, new VenueMapDto(fixture.VenueId, null, 0, null, 1, [new MapSectionDto(Guid.NewGuid(), "GA", 0, null, null, 100, 0, [])]));
        await using (var setupDb = fixture.CreateContext())
        {
            await new AssignMapVersionCommandHandler(new CatalogRepository(setupDb), mapReader)
                .HandleAsync(new AssignMapVersionCommand(
                    aggregate.Shows.Single().Id, Organizer, versionId, Organization));
        }

        await using var publishDb = fixture.CreateContext();
        await using var updateDb = fixture.CreateContext();
        var outbox = new FakeOutboxRepository();
        var publishEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        outbox.BeforeWriteAsync = _ =>
        {
            publishEntered.TrySetResult();
            return releasePublish.Task;
        };
        var publishRepo = new CatalogRepository(publishDb);
        publishRepo.LegacyMapVersions = mapReader;
        var submit = new SubmitEventCommandHandler(
            publishRepo, outbox, new CatalogOptions { AutoApproveEvents = true },
            mapReader, StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        var update = new UpdateVenueCommandHandler(
            new CatalogRepository(updateDb), NullLogger<UpdateVenueCommandHandler>.Instance);

        var publishTask = submit.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        await publishEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var updateTask = update.HandleAsync(new UpdateVenueCommand(
            fixture.VenueId, Organizer, "Changed Hall", null, null, null, "Changed address", Organization));
        releasePublish.TrySetResult();

        await publishTask;
        await updateTask;

        await using var verifyDb = fixture.CreateContext();
        Assert.Equal(EventStatus.Published,
            (await verifyDb.Events.AsNoTracking().SingleAsync(e => e.Id == aggregate.Id)).Status);
        Assert.Equal("Race venue",
            (await verifyDb.Events.AsNoTracking().SingleAsync(e => e.Id == aggregate.Id)).VenueName);
        Assert.Equal("Changed Hall",
            (await verifyDb.Venues.AsNoTracking().SingleAsync(v => v.Id == fixture.VenueId)).Name);
    }

    [CatalogPostgresFact]
    public async Task UpdateTicketAndAssignMap_AreSerializedWithoutAClosedShowMutation()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var map = new VenueMapDto(
            aggregate.VenueId!.Value, null, 0, null, 7, []);
        var mapReader = new StubMapVersionReader();
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var updateRepo = new CatalogRepository(firstDb);
        updateRepo.LegacyMapVersions = mapReader;
        var update = new UpdateTicketTypeCommandHandler(
            updateRepo, mapReader,
            NullLogger<UpdateTicketTypeCommandHandler>.Instance);
        var assign = new AssignMapVersionCommandHandler(
            new CatalogRepository(secondDb), mapReader);
        var ticketId = aggregate.Shows[0].TicketTypes[0].Id;
        var versionId = Guid.NewGuid();
        mapReader.Seed(versionId, map);
        var assignEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAssign = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mapReader.BeforeRead = _ =>
        {
            assignEntered.TrySetResult();
            return releaseAssign.Task;
        };

        var assignTask = assign.HandleAsync(new AssignMapVersionCommand(
            aggregate.Shows[0].Id, Organizer, versionId, Organization));
        await assignEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var updateTask = update.HandleAsync(new UpdateTicketTypeCommand(
            ticketId, Organizer, null, false, 12, Organization, 1));
        releaseAssign.TrySetResult();
        var results = await CaptureAsync(updateTask, assignTask);
        Assert.Contains(results, r => r.Succeeded);
        Assert.All(results.Where(r => !r.Succeeded), r =>
            Assert.True(r.FailedWith is ConflictException or ValidationException or InvalidOperationException));
    }

    [CatalogPostgresFact]
    public async Task UpdateTicketAndSubmit_AreSerializedAndCannotMutateAfterPublish()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true);
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var updateRepo = new CatalogRepository(firstDb);
        updateRepo.LegacyMapVersions = new StubMapVersionReader();
        var update = new UpdateTicketTypeCommandHandler(
            updateRepo, new StubMapVersionReader(),
            NullLogger<UpdateTicketTypeCommandHandler>.Instance);
        var submitOutbox = new FakeOutboxRepository();
        var submitEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSubmit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        submitOutbox.BeforeWriteAsync = _ =>
        {
            submitEntered.TrySetResult();
            return releaseSubmit.Task;
        };
        var submit = new SubmitEventCommandHandler(
            new CatalogRepository(secondDb), submitOutbox, new CatalogOptions { AutoApproveEvents = true },
            new StubMapVersionReader(), StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        var ticketId = aggregate.Shows[0].TicketTypes[0].Id;
        var seedCapacity = aggregate.Shows[0].TicketTypes[0].Capacity;

        var submitTask = submit.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        await submitEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var updateTask = update.HandleAsync(new UpdateTicketTypeCommand(
            ticketId, Organizer, null, false, 12, Organization, 1));
        releaseSubmit.TrySetResult();
        var results = await CaptureAsync(updateTask, submitTask);
        Assert.Contains(results, r => r.Succeeded);
        Assert.All(results.Where(r => !r.Succeeded), r =>
            Assert.True(r.FailedWith is ConflictException or InvalidOperationException or ArgumentException));

        // Không mất cập nhật: thắng thì mang giá trị mới, thua thì giữ nguyên seed.
        await using var verifyDb = fixture.CreateContext();
        var savedTicket = await verifyDb.TicketTypes.AsNoTracking().SingleAsync(t => t.Id == ticketId);
        Assert.Equal(results[0].Succeeded ? 12 : seedCapacity, savedTicket.Capacity);

        var savedEvent = await verifyDb.Events.AsNoTracking().SingleAsync(e => e.Id == aggregate.Id);
        var published = submitOutbox.Written
            .Where(w => w.EventType == CatalogEventTypes.EventPublished)
            .ToList();
        Assert.Equal(savedEvent.Status == EventStatus.Published, published.Count == 1);
        if (published.Count == 1)
        {
            var payload = Assert.IsType<EventPublishedIntegrationEvent>(published[0].Payload);
            var storedIds = (await verifyDb.TicketTypes.AsNoTracking()
                    .Where(t => t.ShowId == aggregate.Shows[0].Id)
                    .Select(t => t.Id).ToListAsync())
                .OrderBy(id => id).ToArray();
            var payloadIds = payload.TicketTypes.Select(t => t.TicketTypeId)
                .OrderBy(id => id).ToArray();
            Assert.Equal(storedIds, payloadIds);
        }
    }

    [CatalogPostgresFact]
    public async Task PublishedOfflineShowWithoutMapVersion_BlocksMigration()
    {
        // Dừng ngay trước gate, rồi dựng đúng dòng legacy mà backfill chưa xử lý.
        // Điểm dừng là migration `AddEventCurrency` — cột Currency phải có mặt để seed
        // được, còn gate (20260925153000) thì phải CHƯA chạy để test còn thấy lỗi.
        await using var fixture = await PostgresCatalogFixture.CreateAsync(
            migrateTo: "20260925130000_AddEventCurrency");
        var eventId = await fixture.SeedLegacyOfflineEventAsync();

        await using var db = fixture.CreateContext();
        // Domain cố ý không cho publish khi thiếu map version, nên dòng legacy chỉ có
        // thể tạo bằng cách đặt trạng thái trực tiếp — đó chính là thứ backfill phải chữa.
        await db.Events.Where(e => e.Id == eventId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, EventStatus.Published));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.MigrateAsync());

        Assert.Contains("backfill immutable map versions", error.Message, StringComparison.Ordinal);
    }

    [CatalogPostgresFact]
    public async Task VenueSnapshotMigration_BackfillsExistingEvents_AndPreservesTheirAddress()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync(
            migrateTo: "20261024100000_DefaultNewEventsToUsd");
        var eventId = await fixture.SeedLegacyOfflineEventAsync();
        await using var db = fixture.CreateContext();
        await db.Database.MigrateAsync();
        var venue = await db.Venues.SingleAsync(v => v.Id == fixture.VenueId);
        venue.Update("Renamed venue", "New province", null, null, "New address");
        await db.SaveChangesAsync();
        var existingEvent = await db.Events.AsNoTracking().SingleAsync(e => e.Id == eventId);
        Assert.Equal("Race venue", existingEvent.VenueName);
        Assert.Equal("Old address", existingEvent.VenueAddressDetail);
        Assert.Null(existingEvent.VenueProvince);
    }

    [CatalogPostgresFact]
    public async Task SameClientIdConcurrentCreates_AreIdempotent()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var sectionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var mapReader = new StubMapVersionReader();
        mapReader.Seed(versionId, new VenueMapDto(
            aggregate.VenueId!.Value, null, 0, null, 1,
            [new MapSectionDto(sectionId, "GA", 0, [0, 0, 10, 0, 10, 10], null, 1, 0, [])]));

        await using (var setupDb = fixture.CreateContext())
        {
            await new AssignMapVersionCommandHandler(
                    new CatalogRepository(setupDb), mapReader)
                .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, Organizer, versionId, Organization));
        }

        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var firstRepo = new CatalogRepository(firstDb);
        var secondRepo = new CatalogRepository(secondDb);
        firstRepo.LegacyMapVersions = mapReader;
        secondRepo.LegacyMapVersions = mapReader;
        var first = new CreateTicketTypeCommandHandler(
            firstRepo, mapReader, new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var second = new CreateTicketTypeCommandHandler(
            secondRepo, mapReader, new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var clientId = Guid.NewGuid();
        var firstCommand = new CreateTicketTypeCommand(
            aggregate.Shows[0].Id, Organizer, sectionId, "Raced", 10m, 1, 1, 1,
            null, null, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), Organization, clientId);
        var secondCommand = firstCommand;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var blocker = fixture.CreateContext();
        await using var blockingTransaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT "Id" FROM events WHERE "Id" = {aggregate.Id} FOR UPDATE""");
        var firstTask = first.HandleAsync(firstCommand);
        var secondTask = second.HandleAsync(secondCommand);
        await blockingTransaction.CommitAsync();
        var results = await CaptureAsync(firstTask, secondTask);

        Assert.All(results, result => Assert.True(result.Succeeded, result.FailedWith?.ToString()));
        await using var verifyDb = fixture.CreateContext();
        var saved = await verifyDb.Shows.AsNoTracking()
            .Include(show => show.TicketTypes)
            .SingleAsync(show => show.Id == aggregate.Shows[0].Id);
        Assert.Equal(2, saved.TicketTypes.Count);
        Assert.Single(saved.TicketTypes, ticket => ticket.Id == clientId);
    }

    [CatalogPostgresFact]
    public async Task SameClientIdConcurrentCreatesAcrossShows_ReturnConflict()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        Guid secondShowId;
        await using (var setupDb = fixture.CreateContext())
        {
            var handler = new CreateShowCommandHandler(
                new CatalogRepository(setupDb), NullLogger<CreateShowCommandHandler>.Instance);
            secondShowId = (await handler.HandleAsync(new CreateShowCommand(
                aggregate.Id, Organizer, aggregate.StartAt.AddHours(1), aggregate.EndAt.AddHours(-1),
                OrganizationId: Organization))).Id;
        }
        var sectionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var mapReader = new StubMapVersionReader();
        mapReader.Seed(versionId, new VenueMapDto(
            aggregate.VenueId!.Value, null, 0, null, 1,
            [new MapSectionDto(sectionId, "GA", 0, [0, 0, 10, 0, 10, 10], null, 1, 0, [])]));
        await using (var setupDb = fixture.CreateContext())
        {
            await new AssignMapVersionCommandHandler(
                    new CatalogRepository(setupDb), mapReader)
                .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, Organizer, versionId, Organization));
        }

        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var firstRepo = new CatalogRepository(firstDb);
        firstRepo.LegacyMapVersions = mapReader;
        var first = new CreateTicketTypeCommandHandler(
            firstRepo, mapReader, new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var second = new CreateTicketTypeCommandHandler(
            new CatalogRepository(secondDb), new StubMapVersionReader(), new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var clientId = Guid.NewGuid();
        var firstCommand = new CreateTicketTypeCommand(
            aggregate.Shows[0].Id, Organizer, sectionId, "Raced", 10m, 1, 1, 1,
            null, null, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), Organization, clientId);
        var secondCommand = new CreateTicketTypeCommand(
            secondShowId, Organizer, null, "Other", 10m, 1, 1, 1,
            null, null, firstCommand.SaleStartAt, firstCommand.SaleEndAt, Organization, clientId);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var blocker = fixture.CreateContext();
        await using var blockingTransaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT "Id" FROM events WHERE "Id" = {aggregate.Id} FOR UPDATE""");
        var firstTask = first.HandleAsync(firstCommand);
        var secondTask = second.HandleAsync(secondCommand);
        await blockingTransaction.CommitAsync();
        var results = await CaptureAsync(firstTask, secondTask);

        Assert.Single(results, result => result.Succeeded);
        Assert.Single(results, result => result.FailedWith is ConflictException);
        await using var verifyDb = fixture.CreateContext();
        Assert.Equal(1, await verifyDb.TicketTypes.CountAsync(ticket => ticket.Id == clientId));
    }

    [CatalogPostgresFact]
    public async Task SameSectionConcurrentCreates_LeaveOneWinner()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var sectionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var mapReader = new StubMapVersionReader();
        mapReader.Seed(versionId, new VenueMapDto(
            aggregate.VenueId!.Value, null, 0, null, 1,
            [new MapSectionDto(sectionId, "GA", 0, [0, 0, 10, 0, 10, 10], null, 1, 0, [])]));
        await using (var setupDb = fixture.CreateContext())
        {
            await new AssignMapVersionCommandHandler(
                    new CatalogRepository(setupDb), mapReader)
                .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, Organizer, versionId, Organization));
        }

        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var firstRepo = new CatalogRepository(firstDb);
        var secondRepo = new CatalogRepository(secondDb);
        firstRepo.LegacyMapVersions = mapReader;
        secondRepo.LegacyMapVersions = mapReader;
        var first = new CreateTicketTypeCommandHandler(
            firstRepo, mapReader, new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var second = new CreateTicketTypeCommandHandler(
            secondRepo, mapReader, new StubMediaReader(),
            NullLogger<CreateTicketTypeCommandHandler>.Instance);
        var firstCommand = new CreateTicketTypeCommand(
            aggregate.Shows[0].Id, Organizer, sectionId, "A", 10m, 1, 1, 1,
            null, null, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), Organization, Guid.NewGuid());
        var secondCommand = firstCommand with { Name = "B", ClientId = Guid.NewGuid() };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var blocker = fixture.CreateContext();
        await using var blockingTransaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT "Id" FROM events WHERE "Id" = {aggregate.Id} FOR UPDATE""");
        var firstTask = first.HandleAsync(firstCommand);
        var secondTask = second.HandleAsync(secondCommand);
        await blockingTransaction.CommitAsync();
        var results = await CaptureAsync(firstTask, secondTask);

        Assert.Single(results, result => result.Succeeded);
        Assert.Single(results, result => result.FailedWith is ConflictException or ValidationException);
        await using var verifyDb = fixture.CreateContext();
        var saved = await verifyDb.Shows.AsNoTracking()
            .Include(show => show.TicketTypes)
            .SingleAsync(show => show.Id == aggregate.Shows[0].Id);
        Assert.Equal(2, saved.TicketTypes.Count);
        Assert.Single(saved.TicketTypes, ticket => ticket.SeatMapSectionId == sectionId);
    }

    [CatalogPostgresFact]
    public async Task ConcurrentSubmit_PublishesExactlyOnce()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true);
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var firstOutbox = new FakeOutboxRepository();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        firstOutbox.BeforeWriteAsync = _ =>
        {
            entered.TrySetResult();
            return release.Task;
        };
        var first = new SubmitEventCommandHandler(
            new CatalogRepository(firstDb), firstOutbox,
            new CatalogOptions { AutoApproveEvents = true }, new StubMapVersionReader(),
            StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        var second = new SubmitEventCommandHandler(
            new CatalogRepository(secondDb), new FakeOutboxRepository(),
            new CatalogOptions { AutoApproveEvents = true }, new StubMapVersionReader(),
            StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);

        var firstTask = first.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var secondTask = second.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        release.TrySetResult();
        var results = await CaptureAsync(firstTask, secondTask);

        Assert.Single(results, result => result.Succeeded);
        Assert.Single(results, result => result.FailedWith is ConflictException);
        await using var verifyDb = fixture.CreateContext();
        var saved = await verifyDb.Events.AsNoTracking().SingleAsync(catalogEvent => catalogEvent.Id == aggregate.Id);
        Assert.Equal(EventStatus.Published, saved.Status);
        Assert.Single(firstOutbox.Written, message => message.EventType == CatalogEventTypes.EventPublished);
    }

    [CatalogPostgresFact]
    public async Task UpdateAndReview_AreSerializedAndDoNotMutateAfterPublish()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true);
        await using (var setupDb = fixture.CreateContext())
        {
            await new SubmitEventCommandHandler(
                    new CatalogRepository(setupDb), new FakeOutboxRepository(),
                    new CatalogOptions { AutoApproveEvents = false }, new StubMapVersionReader(),
                    StubEventPaymentCurrencySupport.All,
                    NullLogger<SubmitEventCommandHandler>.Instance)
                .HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        }

        await using var updateDb = fixture.CreateContext();
        await using var reviewDb = fixture.CreateContext();
        var updateRepo = new CatalogRepository(updateDb);
        updateRepo.LegacyMapVersions = new StubMapVersionReader();
        var update = new UpdateTicketTypeCommandHandler(
            updateRepo, new StubMapVersionReader(),
            NullLogger<UpdateTicketTypeCommandHandler>.Instance);
        var reviewOutbox = new FakeOutboxRepository();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reviewOutbox.BeforeWriteAsync = _ =>
        {
            entered.TrySetResult();
            return release.Task;
        };
        var review = new ReviewEventCommandHandler(
            new CatalogRepository(reviewDb), reviewOutbox, new InMemoryAuditLogService(),
            new StubMapVersionReader(), StubEventPaymentCurrencySupport.All);
        var ticketId = aggregate.Shows[0].TicketTypes[0].Id;

        var reviewTask = review.HandleAsync(new ReviewEventCommand(
            aggregate.Id, Approve: true, Reason: null, ExpectedUpdatedAt: null, ReviewerId: Guid.NewGuid()));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var updateTask = update.HandleAsync(new UpdateTicketTypeCommand(
            ticketId, Organizer, null, false, 12, Organization, 1));
        release.TrySetResult();
        var results = await CaptureAsync(updateTask, reviewTask);

        Assert.Single(results, result => result.Succeeded);
        Assert.Single(results, result => result.FailedWith is ConflictException);
        await using var verifyDb = fixture.CreateContext();
        var saved = await verifyDb.Shows.AsNoTracking()
            .Include(show => show.TicketTypes)
            .SingleAsync(show => show.Id == aggregate.Shows[0].Id);
        Assert.Equal(EventStatus.Published, (await verifyDb.Events.AsNoTracking().SingleAsync(catalogEvent => catalogEvent.Id == aggregate.Id)).Status);
        Assert.Equal(10, saved.TicketTypes.Single(ticket => ticket.Id == ticketId).Capacity);
    }

    [CatalogPostgresFact]
    public async Task SubmitAndMapSave_AreSerializedAndKeepAssignedSnapshot()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var venueId = aggregate.VenueId!.Value;
        long initialVersion;
        Guid assignedSnapshotId;
        await using (var setupMapDb = fixture.CreateMapContext())
        await using (var setupCatalogDb = fixture.CreateContext())
        {
            var setupService = new VenueMapService(
                setupMapDb,
                new CatalogMapDefinitionVenueScope(setupCatalogDb),
                new DbMapVersionReader(setupMapDb),
                new StubMediaReader());
            var setupRequest = new SaveVenueMapRequest(
                null, 0,
                [new SectionRequest(null, "Race", 0, [0, 0, 10, 0, 10, 10], "#3b82f6", 10, null)],
                ExpectedVersion: 0);
            var firstPut = await setupService.SaveVenueMapAsync(venueId, setupRequest, Organizer, Organization);
            var snapshot = await setupService.CreateMapVersionAsync(
                venueId, Organizer, Guid.NewGuid(), Organization, firstPut.Version);
            initialVersion = firstPut.Version;
            assignedSnapshotId = snapshot.VersionId;
            await new AssignMapVersionCommandHandler(
                    new CatalogRepository(setupCatalogDb), new DbMapVersionReader(setupMapDb))
                .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, Organizer, snapshot.VersionId, Organization));
        }

        await using var submitCatalogDb = fixture.CreateContext();
        await using var submitMapDb = fixture.CreateMapContext();
        await using var saveMapDb = fixture.CreateMapContext();
        await using var saveCatalogDb = fixture.CreateContext();
        var submitOutbox = new FakeOutboxRepository();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        submitOutbox.BeforeWriteAsync = _ =>
        {
            entered.TrySetResult();
            return release.Task;
        };
        var submitRepo = new CatalogRepository(submitCatalogDb);
        submitRepo.LegacyMapVersions = new DbMapVersionReader(submitMapDb);
        var submit = new SubmitEventCommandHandler(
            submitRepo, submitOutbox,
            new CatalogOptions { AutoApproveEvents = true }, new DbMapVersionReader(submitMapDb),
            StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        var saveService = new VenueMapService(
            saveMapDb,
            new CatalogMapDefinitionVenueScope(saveCatalogDb),
            new DbMapVersionReader(saveMapDb),
            new StubMediaReader());
        var saveRequest = new SaveVenueMapRequest(
            null, 0,
            [new SectionRequest(null, "Race updated", 0, [0, 0, 10, 0, 10, 10], "#3b82f6", 10, null)],
            ExpectedVersion: checked((int)initialVersion));

        var submitTask = submit.HandleAsync(new SubmitEventCommand(aggregate.Id, Organizer, Organization));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var saveTask = saveService.SaveVenueMapAsync(venueId, saveRequest, Organizer, Organization);
        release.TrySetResult();
        var results = await CaptureAsync(submitTask, saveTask);

        Assert.Equal(2, results.Count(result => result.Succeeded));
        await using var verifyDb = fixture.CreateContext();
        var savedEvent = await verifyDb.Events.AsNoTracking().SingleAsync(catalogEvent => catalogEvent.Id == aggregate.Id);
        Assert.Equal(EventStatus.Published, savedEvent.Status);
        var publishedShow = await verifyDb.Shows.AsNoTracking().SingleAsync(show => show.Id == aggregate.Shows[0].Id);
        Assert.Equal(assignedSnapshotId, publishedShow.MapVersionId);
        await using var verifyMapDb = fixture.CreateMapContext();
        var revision = await verifyMapDb.VenueMapRevisions.AsNoTracking()
            .SingleAsync(mapRevision => mapRevision.CatalogVenueId == venueId);
        Assert.Equal(initialVersion + 1, revision.Version);
    }

    [CatalogPostgresFact]
    public async Task VenueMap_RenameSectionAndSwapRowLabels_PreservesIdsInOneRevision()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var catalogDb = fixture.CreateContext();
        await using var mapDb = fixture.CreateMapContext();
        var service = new VenueMapService(
            mapDb, new CatalogMapDefinitionVenueScope(catalogDb),
            new DbMapVersionReader(mapDb), new StubMediaReader());
        var seated = new SectionRequest(null, "A", 1, null, null, null,
            [new RowRequest(null, "A", 0, 2), new RowRequest(null, "B", 1, 3)]);
        var first = await service.SaveVenueMapAsync(fixture.VenueId,
            new SaveVenueMapRequest(null, 0, [seated], ExpectedVersion: 0), Organizer, Organization);
        var original = Assert.Single(first.Sections);
        var a = original.Rows[0];
        var b = original.Rows[1];
        mapDb.ChangeTracker.Clear();

        var added = new SectionRequest(null, "A", 0, null, null, 40, null);
        var renamed = seated with
        {
            Id = original.Id,
            Name = "B",
            Rows = [new RowRequest(a.Id, "B", 0, a.SeatCount), new RowRequest(b.Id, "A", 1, b.SeatCount)],
        };
        var second = await service.SaveVenueMapAsync(fixture.VenueId,
            new SaveVenueMapRequest(null, 0, [added, renamed], ExpectedVersion: first.Version), Organizer, Organization);
        Assert.Equal(first.Version + 1, second.Version);

        mapDb.ChangeTracker.Clear();
        var loaded = await service.GetVenueMapAsync(fixture.VenueId, Organizer, Organization);
        Assert.NotNull(loaded);
        Assert.Equal(second.Version, loaded.Version);
        Assert.Equal(2, loaded.Sections.Count);
        var ga = loaded.Sections.Single(s => s.Name == "A");
        Assert.NotEqual(original.Id, ga.Id);
        Assert.Equal(40, ga.GaCapacity);
        var updated = loaded.Sections.Single(s => s.Name == "B");
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(2, updated.Rows.Count);
        var newB = updated.Rows.Single(r => r.RowLabel == "B");
        var newA = updated.Rows.Single(r => r.RowLabel == "A");
        Assert.Equal(a.Id, newB.Id);
        Assert.Equal(a.Seats, newB.Seats);
        Assert.Equal(b.Id, newA.Id);
        Assert.Equal(b.Seats, newA.Seats);
    }

    [CatalogPostgresFact]
    public async Task PutSnapshotAssignRelinkAndSecondPut_PersistTheSameImmutableLayout()
    {
        await using var fixture = await PostgresCatalogFixture.CreateAsync();
        var aggregate = await fixture.SeedAsync(includeTicket: true, offline: true);
        var actor = Organizer;
        var mapDb = fixture.CreateMapContext();
        await using (mapDb)
        {
            var catalogDb = fixture.CreateContext();
            await using (catalogDb)
            {
                var scope = new CatalogMapDefinitionVenueScope(catalogDb);
                var mapService = new VenueMapService(
                    mapDb,
                    scope,
                    new DbMapVersionReader(mapDb),
                    new StubMediaReader());
                var request = new SaveVenueMapRequest(
                    null,
                    0,
                    [new SectionRequest(null, "End-to-end", 0, [0, 0, 10, 0, 10, 10], "#3b82f6", 10, null)],
                    ExpectedVersion: 0);

                var firstPut = await mapService.SaveVenueMapAsync(aggregate.VenueId!.Value, request, actor, Organization);
                Assert.Equal(1, firstPut.Version);
                var firstSnapshot = await mapService.CreateMapVersionAsync(
                    aggregate.VenueId.Value, actor, Guid.NewGuid(), Organization, firstPut.Version);
                var repository = new CatalogRepository(catalogDb);
                repository.LegacyMapVersions = new DbMapVersionReader(mapDb);
                await new AssignMapVersionCommandHandler(repository, new DbMapVersionReader(mapDb))
                    .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, actor, firstSnapshot.VersionId, Organization));

                var ticketId = aggregate.Shows[0].TicketTypes[0].Id;
                await new UpdateTicketTypeCommandHandler(
                        repository, new DbMapVersionReader(mapDb), NullLogger<UpdateTicketTypeCommandHandler>.Instance)
                    .HandleAsync(new UpdateTicketTypeCommand(
                        ticketId, actor, firstPut.Sections.Single().Id, true, 10, Organization, aggregate.Shows[0].TicketTypes[0].Revision));

                var secondPut = await mapService.SaveVenueMapAsync(
                    aggregate.VenueId.Value,
                    request with { ExpectedVersion = firstPut.Version },
                    actor, Organization);
                Assert.Equal(2, secondPut.Version);
                var secondSnapshot = await mapService.CreateMapVersionAsync(
                    aggregate.VenueId.Value, actor, Guid.NewGuid(), Organization, secondPut.Version);
                await new AssignMapVersionCommandHandler(repository, new DbMapVersionReader(mapDb))
                    .HandleAsync(new AssignMapVersionCommand(aggregate.Shows[0].Id, actor, secondSnapshot.VersionId, Organization));

                await catalogDb.SaveChangesAsync();
                var savedShow = await catalogDb.Shows.AsNoTracking()
                    .Include(s => s.TicketTypes)
                    .SingleAsync(s => s.Id == aggregate.Shows[0].Id);
                Assert.Equal(secondSnapshot.VersionId, savedShow.MapVersionId);
                Assert.Equal(firstPut.Sections.Single().Id, savedShow.TicketTypes.Single().SeatMapSectionId);
                await Assert.ThrowsAsync<PostgresException>(async () =>
                {
                    await mapDb.Database.ExecuteSqlInterpolatedAsync(
                        $"UPDATE \"map_versions\" SET \"SchemaVersion\" = \"SchemaVersion\" WHERE \"Id\" = {secondSnapshot.VersionId}");
                });
            }
        }
    }

    private static async Task<List<Attempt>> CaptureAsync(params Task[] tasks)
    {
        var attempts = new List<Attempt>();
        foreach (var task in tasks)
        {
            try { await task; attempts.Add(new Attempt(true, null)); }
            catch (Exception ex) { attempts.Add(new Attempt(false, ex)); }
        }
        return attempts;
    }

    private sealed record Attempt(bool Succeeded, Exception? FailedWith);

    internal sealed class PostgresCatalogFixture : IAsyncDisposable
    {
        private readonly string _adminConnectionString;
        private readonly string _schema;
        public string ConnectionString { get; }
        public Guid VenueId { get; } = Guid.NewGuid();

        private PostgresCatalogFixture(string admin, string schema, string connection)
        {
            _adminConnectionString = admin;
            _schema = schema;
            ConnectionString = connection;
        }

        public static async Task<PostgresCatalogFixture> CreateAsync(string? migrateTo = null)
        {
            var admin = TicketSectionLinkPostgres.ResolveConnectionString();
            var schema = $"catalog_race_{Guid.NewGuid():N}";
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE SCHEMA \"{schema}\"";
            await command.ExecuteNonQueryAsync();
            var builder = new NpgsqlConnectionStringBuilder(admin) { SearchPath = schema };
            var fixture = new PostgresCatalogFixture(admin, schema, builder.ConnectionString);
            await using (var identityDb = new IdentityDbContext(
                new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(admin).Options))
            {
                await identityDb.Database.MigrateAsync();
            }

            await using var db = fixture.CreateContext();
            await db.Database.MigrateAsync(migrateTo);
            await db.Database.OpenConnectionAsync();
            await using var seedOrganization = db.Database.GetDbConnection().CreateCommand();
            seedOrganization.CommandText = "INSERT INTO identity.organizations (id, legal_name, display_name, status, version, created_at, updated_at) VALUES (@id, 'Race', 'Race', 'active', 1, now(), now()) ON CONFLICT (id) DO NOTHING";
            var organizationParameter = seedOrganization.CreateParameter();
            organizationParameter.ParameterName = "id";
            organizationParameter.Value = Organization;
            seedOrganization.Parameters.Add(organizationParameter);
            await seedOrganization.ExecuteNonQueryAsync();
            await db.Database.CloseConnectionAsync();
            await using var mapDb = fixture.CreateMapContext();
            await mapDb.Database.MigrateAsync();
            return fixture;
        }

        public CatalogDbContext CreateContext() => new(
            new DbContextOptionsBuilder<CatalogDbContext>()
                .UseNpgsql(ConnectionString)
                .Options);

        public MapDefinitionDbContext CreateMapContext() => new(
            new DbContextOptionsBuilder<MapDefinitionDbContext>()
                .UseNpgsql(ConnectionString)
                .Options);

        public async Task<Event> SeedAsync(bool includeTicket, bool offline = false)
        {
            // Seed dùng model EF hiện tại. Khi fixture dừng ở migration cũ (trước
            // AddEventAndVenueTimeZone), tạm thêm cột TimeZone để INSERT chạy được rồi bỏ đi,
            // trả schema về đúng trạng thái cũ cho phần migration mà test muốn kiểm.
            var addedTimeZone = !await TimeZoneColumnExistsAsync();
            if (addedTimeZone) await SetLegacyTimeZoneColumnsAsync(add: true);
            try
            {
                return await SeedCurrentModelAsync(includeTicket, offline);
            }
            finally
            {
                if (addedTimeZone) await SetLegacyTimeZoneColumnsAsync(add: false);
            }
        }

        private async Task<bool> TimeZoneColumnExistsAsync()
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'events' AND column_name = 'TimeZone')",
                connection);
            return (bool)(await command.ExecuteScalarAsync())!;
        }

        public async Task SetLegacyTimeZoneColumnsAsync(bool add)
        {
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            var sql = add
                ? """ALTER TABLE venues ADD COLUMN "TimeZone" character varying(64) NOT NULL DEFAULT 'Asia/Ho_Chi_Minh'; ALTER TABLE events ADD COLUMN "TimeZone" character varying(64) NOT NULL DEFAULT 'Asia/Ho_Chi_Minh';"""
                : """ALTER TABLE venues DROP COLUMN "TimeZone"; ALTER TABLE events DROP COLUMN "TimeZone";""";
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        private async Task<Event> SeedCurrentModelAsync(bool includeTicket, bool offline)
        {
            await using var db = CreateContext();
            var venue = offline
                ? Venue.Create("Race venue", null, null, null, null, Organizer, Organization, VenueId)
                : null;
            if (venue is not null) db.Venues.Add(venue);
            var start = DateTime.UtcNow.AddHours(1);
            var aggregate = Event.Create(
                title: "Race event",
                description: null,
                category: null,
                mode: offline ? EventMode.Offline : EventMode.Online,
                venueId: offline ? VenueId : null,
                bannerMediaId: Guid.NewGuid(),
                bannerMobileMediaId: null,
                deliveryMode: null,
                refundPolicy: null,
                supportContactName: null,
                supportContactPhone: null,
                seoKeywords: null,
                bankName: null,
                bankAccountNumber: null,
                bankAccountHolder: null,
                bankBranch: null,
                organizerName: null,
                organizerInfo: null,
                organizerLogoMediaId: null,
                organizerId: Organizer,
                startAt: start.AddHours(-1),
                endAt: start.AddHours(2),
                organizationId: Organization);
            aggregate.CaptureVenueDetails(venue);
            var show = aggregate.AddShow(start, start.AddHours(1));
            if (includeTicket)
                show.AddTicketType(null, "Existing GA", 10m, 10, 1, 5, null, null,
                    DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
            db.Events.Add(aggregate);
            await db.SaveChangesAsync();
            return aggregate;
        }

        public async Task<Guid> SeedLegacyOfflineEventAsync()
        {
            await using var db = CreateContext();
            var eventId = Guid.NewGuid();
            var showId = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO venues ("Id", "Name", "OrganizerId", "OrganizationId", "AddressDetail", "CreatedAt", "UpdatedAt")
                VALUES ({VenueId}, 'Race venue', {Organizer}, {Organization}, 'Old address', now(), now());
                INSERT INTO events ("Id", "Title", "Mode", "VenueId", "OrganizerId", "OrganizationId", "Currency", "Status", "StartAt", "EndAt", "CreatedAt", "UpdatedAt")
                VALUES ({eventId}, 'Legacy event', 'Offline', {VenueId}, {Organizer}, {Organization}, 'USD', 'Draft', now(), now() + interval '2 hours', now(), now());
                INSERT INTO shows ("Id", "EventId", "StartAt", "EndAt", "Status", "CreatedAt", "UpdatedAt")
                VALUES ({showId}, {eventId}, now(), now() + interval '1 hour', 'Scheduled', now(), now());
                """);
            return eventId;
        }

        public async ValueTask DisposeAsync()
        {
            await using var connection = new NpgsqlConnection(_adminConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE";
            await command.ExecuteNonQueryAsync();
        }
    }
}
