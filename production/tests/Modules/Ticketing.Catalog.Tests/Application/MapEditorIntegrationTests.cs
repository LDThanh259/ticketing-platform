using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

public sealed class MapEditorIntegrationTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid OrganizationId = Guid.NewGuid();
    private static readonly Guid VenueId = Guid.NewGuid();

    private static (CatalogDbContext Db, StubMapVersionReader MapReader, StubMapSnapshotCreator SnapshotCreator) CreateHarness()
    {
        var dbName = $"map-editor-tests-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        var db = new CatalogDbContext(options);

        var venue = Venue.Create("National Stadium", "Hanoi", "Ba Dinh", null, "1 Lieu Giai", OrganizerId, OrganizationId, VenueId);
        db.Venues.Add(venue);
        db.SaveChanges();

        var mapReader = new StubMapVersionReader();
        var snapshotCreator = new StubMapSnapshotCreator { MapReader = mapReader };

        return (db, mapReader, snapshotCreator);
    }

    private static Event CreateTestEvent(
        CatalogDbContext db,
        DateTime? startAt = null,
        DateTime? endAt = null,
        Guid? orgId = null,
        Guid? actorId = null)
    {
        var evStart = startAt ?? DateTime.UtcNow.AddDays(10);
        var evEnd = endAt ?? DateTime.UtcNow.AddDays(20);
        var ev = Event.Create(
            title: "Rock Concert 2026",
            description: "Live concert",
            category: null,
            mode: EventMode.Offline,
            venueId: VenueId,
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
            organizerName: "Rock Org",
            organizerInfo: null,
            organizerLogoMediaId: null,
            organizerId: actorId ?? OrganizerId,
            startAt: evStart,
            endAt: evEnd,
            now: DateTime.UtcNow,
            organizationId: orgId ?? OrganizationId);

        db.Events.Add(ev);
        db.SaveChanges();
        return ev;
    }

    private static VenueMapDto CreateSampleVenueMap(Guid venueId, Guid sectionAId, Guid sectionBId)
    {
        return new VenueMapDto(
            VenueId: venueId,
            MapImageUrl: null,
            MapImageRotation: 0,
            UpdatedAt: DateTime.UtcNow,
            Version: 1,
            Sections:
            [
                new MapSectionDto(
                    Id: sectionAId,
                    Name: "VIP A",
                    Type: (int)MapSectionType.Seated,
                    Points: [0, 0, 10, 0, 10, 10, 0, 10],
                    Color: "#ff0000",
                    GaCapacity: null,
                    SeatCount: 2,
                    Rows:
                    [
                        new MapRowDto(
                            Id: Guid.NewGuid(),
                            RowLabel: "Row 1",
                            DisplayOrder: 0,
                            SeatCount: 2,
                            Seats:
                            [
                                new MapSeatDto(Guid.NewGuid(), "A1", 0, 0, true),
                                new MapSeatDto(Guid.NewGuid(), "A2", 1, 0, true),
                                new MapSeatDto(Guid.NewGuid(), "A3", 2, 0, false) // 1 inactive seat
                            ],
                            IsGenerated: true)
                    ]),
                new MapSectionDto(
                    Id: sectionBId,
                    Name: "GA Standing",
                    Type: (int)MapSectionType.Ga,
                    Points: [20, 0, 30, 0, 30, 10, 20, 10],
                    Color: "#00ff00",
                    GaCapacity: 100, // Physical safety limit = 100
                    SeatCount: 0,
                    Rows: [])
            ]);
    }

    // =========================================================================
    // 1. GetEventEditorAsync Tests
    // =========================================================================

    [Fact]
    public async Task GetEventEditor_Success_ReturnsFullContextWithDraftAndTemplateMap()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "VIP", 500_000m, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Unconfigured);
        var draft = EventDraft.Create(ev.Id, VenueId, "{\"selectedShowId\":null}", OrganizerId);
        db.EventDrafts.Add(draft);
        await db.SaveChangesAsync();

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var templateMap = CreateSampleVenueMap(VenueId, secA, secB);
        var mapVersionId = Guid.NewGuid();
        mapReader.Seed(mapVersionId, templateMap);

        var queries = new EditorQueries(db, mapReader);
        var result = await queries.GetEventEditorAsync(new GetEventEditorQuery(ev.Id, OrganizerId, OrganizationId));

        Assert.NotNull(result);
        Assert.Equal(ev.Id, result.EventId);
        Assert.Equal(VenueId, result.VenueId);
        Assert.Equal("National Stadium", result.VenueName);
        Assert.Single(result.Shows);
        Assert.Equal(show.Id, result.Shows[0].ShowId);
        Assert.Equal(1, result.Shows[0].ConfigRevision);
        Assert.Single(result.Shows[0].TicketTypes);
        Assert.Equal(ticket.Id, result.Shows[0].TicketTypes[0].Id);
        Assert.Equal(TicketSalesMode.Unconfigured, result.Shows[0].TicketTypes[0].SalesMode);
        Assert.NotNull(result.ServerDraft);
        Assert.Equal(1, result.ServerDraft!.Revision);
        Assert.NotNull(result.VenueTemplateMap);
        Assert.Equal(2, result.VenueTemplateMap!.Sections.Count);
    }

    [Fact]
    public async Task GetEventEditor_WithoutDraft_ReturnsNullDraft()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var queries = new EditorQueries(db, mapReader);

        var result = await queries.GetEventEditorAsync(new GetEventEditorQuery(ev.Id, OrganizerId, OrganizationId));

        Assert.NotNull(result);
        Assert.Null(result.ServerDraft);
    }

    [Fact]
    public async Task GetEventEditor_Unauthorized_ThrowsForbiddenException()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var queries = new EditorQueries(db, mapReader);

        var ex = await Assert.ThrowsAsync<ForbiddenException>(() =>
            queries.GetEventEditorAsync(new GetEventEditorQuery(ev.Id, Guid.NewGuid(), OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotOwned, ex.ErrorCode);
    }

    [Fact]
    public async Task GetEventEditor_NonExistentEvent_ThrowsNotFoundException()
    {
        var (db, mapReader, _) = CreateHarness();
        var queries = new EditorQueries(db, mapReader);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            queries.GetEventEditorAsync(new GetEventEditorQuery(Guid.NewGuid(), OrganizerId, OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotFound, ex.ErrorCode);
    }

    // =========================================================================
    // 2. SaveEventDraftCommandHandler Tests
    // =========================================================================

    [Fact]
    public async Task SaveEventDraft_NewDraft_CreatesRevision1()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        var response = await handler.HandleAsync(new SaveEventDraftCommand(
            ev.Id,
            ExpectedRevision: 0,
            SchemaVersion: 1,
            DraftJson: "{\"step\":1}",
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        Assert.Equal(1, response.Revision);

        var draft = await db.EventDrafts.FirstOrDefaultAsync(d => d.EventId == ev.Id);
        Assert.NotNull(draft);
        Assert.Equal(1, draft.Revision);
        Assert.Equal("{\"step\":1}", draft.DraftJson);
    }

    [Fact]
    public async Task SaveEventDraft_UpdateDraft_IncrementsRevision()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        // First save -> rev 1
        await handler.HandleAsync(new SaveEventDraftCommand(
            ev.Id, ExpectedRevision: 0, SchemaVersion: 1, DraftJson: "{\"v\":1}", ActorId: OrganizerId, OrganizationId: OrganizationId));

        // Second save -> rev 2
        var response2 = await handler.HandleAsync(new SaveEventDraftCommand(
            ev.Id, ExpectedRevision: 1, SchemaVersion: 1, DraftJson: "{\"v\":2}", ActorId: OrganizerId, OrganizationId: OrganizationId));

        Assert.Equal(2, response2.Revision);

        var draft = await db.EventDrafts.FirstOrDefaultAsync(d => d.EventId == ev.Id);
        Assert.Equal(2, draft!.Revision);
        Assert.Equal("{\"v\":2}", draft.DraftJson);
    }

    [Fact]
    public async Task SaveEventDraft_RevisionMismatch_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        await handler.HandleAsync(new SaveEventDraftCommand(
            ev.Id, ExpectedRevision: 0, SchemaVersion: 1, DraftJson: "{\"v\":1}", ActorId: OrganizerId, OrganizationId: OrganizationId));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new SaveEventDraftCommand(
                ev.Id, ExpectedRevision: 99, SchemaVersion: 1, DraftJson: "{\"v\":2}", ActorId: OrganizerId, OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.DraftConcurrentModification, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveEventDraft_OversizedPayload_ThrowsValidationException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        var bigJson = new string('x', EventDraft.MaxDraftBytes + 10);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveEventDraftCommand(
                ev.Id, ExpectedRevision: 0, SchemaVersion: 1, DraftJson: bigJson, ActorId: OrganizerId, OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.DraftSizeExceeded, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveEventDraft_InvalidSchemaVersion_ThrowsValidationException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveEventDraftCommand(
                ev.Id, ExpectedRevision: 0, SchemaVersion: 0, DraftJson: "{}", ActorId: OrganizerId, OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.InvalidSchemaVersion, ex.ErrorCode);
    }

    // =========================================================================
    // 3. SaveShowConfigurationCommandHandler Tests
    // =========================================================================

    [Fact]
    public async Task SaveShowConfiguration_DuplicateSection_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var t1 = show.AddTicketType(null, "VIP 1", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        var t2 = show.AddTicketType(null, "VIP 2", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var secId = Guid.NewGuid();
        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.Mapped, secId, null),
                    new TicketAssignmentRequest(t2.Id, TicketSalesMode.Mapped, secId, null)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.DuplicateSectionAssignment, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_TicketAssignedMultipleSections_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var t1 = show.AddTicketType(null, "VIP 1", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var sec1 = Guid.NewGuid();
        var sec2 = Guid.NewGuid();
        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.Mapped, sec1, null),
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.Mapped, sec2, null)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.TicketAssignedMultipleSections, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_TicketBelongsToAnotherShow_ThrowsDomainException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show1 = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var show2 = ev.AddShow(ev.StartAt.AddDays(3), ev.StartAt.AddDays(4));
        var tFromShow2 = show2.AddTicketType(null, "Ticket Show 2", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show1.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(tFromShow2.Id, TicketSalesMode.GeneralAdmission, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.InvalidTicketShowMismatch, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_OptimisticConcurrencyConflict_ThrowsConflictException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 99, // Current is 1
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments: [],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ShowConfigConflict, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_IdempotentRetry_ReturnsMatchingResponseWithoutReincrementing()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "GA Regular", 100, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var idempotencyKey = Guid.NewGuid();

        var command = new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: idempotencyKey,
            MapSnapshot: null,
            TicketAssignments:
            [
                new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 50)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId);

        // First call
        var resp1 = await handler.HandleAsync(command);
        Assert.Equal(2, resp1.ConfigRevision);

        // Replay call with same idempotency key and expectedRevision 1 (client retried after drop)
        var resp2 = await handler.HandleAsync(command);
        Assert.Equal(2, resp2.ConfigRevision);
        Assert.Equal(resp1.ShowId, resp2.ShowId);
    }

    [Fact]
    public async Task SaveShowConfiguration_SectionSwap_SucceedsWithoutConstraintViolation()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var t1 = show.AddTicketType(secA, "Ticket A", 100, 2, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Mapped);
        var t2 = show.AddTicketType(secB, "Ticket B", 100, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Mapped);
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        // Swap: t1 -> secB (GA), t2 -> secA (Seated)
        var swapResponse = await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: null,
            MapSnapshot: null,
            TicketAssignments:
            [
                new TicketAssignmentRequest(t1.Id, TicketSalesMode.Mapped, secB, OverrideCapacity: 50),
                new TicketAssignmentRequest(t2.Id, TicketSalesMode.Mapped, secA, OverrideCapacity: null)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        Assert.Equal(2, swapResponse.ConfigRevision);
        Assert.Equal(secB, swapResponse.Tickets.First(t => t.TicketTypeId == t1.Id).SeatMapSectionId);
        Assert.Equal(secA, swapResponse.Tickets.First(t => t.TicketTypeId == t2.Id).SeatMapSectionId);
    }

    [Fact]
    public async Task SaveShowConfiguration_SeatedMap_SyncsActiveSeatsAndAllocations()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid(); // Has 2 active seats, 1 inactive seat in sample map
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(null, "VIP Seated", 100, 999, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var response = await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: null,
            MapSnapshot: null,
            TicketAssignments:
            [
                new TicketAssignmentRequest(ticket.Id, TicketSalesMode.Mapped, secA, null)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        var updatedTicket = response.Tickets.First(t => t.TicketTypeId == ticket.Id);
        Assert.Equal(2, updatedTicket.Capacity); // 2 active seats
        Assert.Equal(2, updatedTicket.AllocatedSeatsCount); // 2 allocations created
    }

    [Fact]
    public async Task SaveShowConfiguration_GaMap_EnforcesPhysicalSafetyLimit()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid(); // GaCapacity = 100
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(null, "GA Regular", 100, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        // Override capacity = 150 > safety limit 100 -> throws
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, TicketSalesMode.Mapped, secB, OverrideCapacity: 150)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.PhysicalSafetyLimitExceeded, ex.ErrorCode);
    }

    [Theory]
    [InlineData(100, false, 80)]
    [InlineData(0, false, 80)]
    [InlineData(0, true, 80)]
    [InlineData(0, true, null)]
    public async Task SaveShowConfiguration_GaMap_WithinSafetyLimit_Succeeds(int safetyLimit, bool includeSnapshot, int? overrideCapacity)
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var sample = CreateSampleVenueMap(VenueId, secA, secB);
        var map = sample with
        {
            Sections = sample.Sections.Select(section => section.Id == secB
                ? section with { GaCapacity = safetyLimit } : section).ToArray()
        };
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(null, "GA Regular", 100, 27, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var response = await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: null,
            MapSnapshot: includeSnapshot ? map : null,
            TicketAssignments:
            [
                new TicketAssignmentRequest(ticket.Id, TicketSalesMode.Mapped, secB, OverrideCapacity: overrideCapacity)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        var updatedTicket = response.Tickets.First(t => t.TicketTypeId == ticket.Id);
        var expectedCapacity = overrideCapacity ?? 27;
        Assert.Equal(expectedCapacity, updatedTicket.Capacity);
        Assert.Equal(0, updatedTicket.AllocatedSeatsCount); // GA has 0 seat allocations
        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));
        Assert.True(preview.IsReadyForSale);
        Assert.Empty(preview.ValidationIssues);
        var savedMap = (await queries.GetEventEditorAsync(new GetEventEditorQuery(ev.Id, OrganizerId, OrganizationId)))
            .Shows.Single().ShowMap!;
        Assert.Equal(safetyLimit, savedMap.Sections.Single(section => section.Id == secB).GaCapacity);
        Assert.True(savedMap.IsTicketCapacityValid(secB, expectedCapacity));
        Assert.True(savedMap.AreShowTicketAllocationsValid([new ShowTicketAllocation(secB, expectedCapacity)]));
    }

    [Fact]
    public async Task SaveShowConfiguration_CreatesSnapshot_WithSourceEventId()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Standard Ticket", 100, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);

        var expectedSnapshotId = Guid.NewGuid();
        snapshotCreator.SnapshotIdGenerator = _ => expectedSnapshotId;

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var response = await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: null,
            MapSnapshot: map,
            TicketAssignments:
            [
                new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 50)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        Assert.NotNull(response.ShowMapRevision);
        Assert.Equal(expectedSnapshotId, response.MapVersionId);
        var call = Assert.Single(snapshotCreator.Calls);
        Assert.Equal(ev.Id, call.SourceEventId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(map, await mapReader.GetMapAsync(expectedSnapshotId)));
    }

    [Fact]
    public async Task SaveShowConfiguration_WithUnconfiguredTicket_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Unconfigured Ticket", 100, 50, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, TicketSalesMode.Unconfigured, null, null)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("chưa được cấu hình chế độ bán", ex.Message);
    }

    // =========================================================================
    // 4. UpdateShowScheduleCommandHandler Tests
    // =========================================================================

    [Fact]
    public async Task UpdateShowSchedule_ValidTime_UpdatesStartAndEndAt()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        await db.SaveChangesAsync();

        var handler = new UpdateShowScheduleCommandHandler(db);
        var newStart = ev.StartAt.AddDays(3);
        var newEnd = ev.StartAt.AddDays(4);

        var response = await handler.HandleAsync(new UpdateShowScheduleCommand(
            show.Id,
            newStart,
            newEnd,
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        Assert.Equal(newStart, response.StartAt);
        Assert.Equal(newEnd, response.EndAt);
    }

    [Fact]
    public async Task UpdateShowSchedule_OutsideEventWindow_ThrowsValidationException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        await db.SaveChangesAsync();

        var handler = new UpdateShowScheduleCommandHandler(db);

        // Start before event starts
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new UpdateShowScheduleCommand(
                show.Id,
                ev.StartAt.AddDays(-1),
                ev.StartAt.AddDays(2),
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.InvalidShowTimeWindow, ex.ErrorCode);
    }

    // =========================================================================
    // 5. DeleteShowCommandHandler Tests
    // =========================================================================

    [Fact]
    public async Task DeleteShow_DraftShow_SuccessfullyDeletes()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        await db.SaveChangesAsync();

        var handler = new DeleteShowCommandHandler(db);
        await handler.HandleAsync(new DeleteShowCommand(show.Id, OrganizerId, OrganizationId));

        var reloadedShow = await db.Shows.FirstOrDefaultAsync(s => s.Id == show.Id);
        Assert.Null(reloadedShow);
    }

    [Fact]
    public async Task DeleteShow_ActiveTickets_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "OnSale Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        ticket.MarkOnSale();
        await db.SaveChangesAsync();

        var handler = new DeleteShowCommandHandler(db);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new DeleteShowCommand(show.Id, OrganizerId, OrganizationId)));

        Assert.Equal(BusinessErrorCodes.CannotDeleteActiveShow, ex.ErrorCode);
    }

    // =========================================================================
    // 6. DeleteTicketTypeCommandHandler Tests
    // =========================================================================

    [Fact]
    public async Task DeleteTicketType_DraftTicket_SuccessfullyDeletes()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Scheduled Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new DeleteTicketTypeCommandHandler(db);
        await handler.HandleAsync(new DeleteTicketTypeCommand(ticket.Id, OrganizerId, OrganizationId));

        var reloaded = await db.TicketTypes.FirstOrDefaultAsync(t => t.Id == ticket.Id);
        Assert.Null(reloaded);
    }

    [Fact]
    public async Task DeleteTicketType_PublishedTicket_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "OnSale Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        ticket.MarkOnSale();
        await db.SaveChangesAsync();

        var handler = new DeleteTicketTypeCommandHandler(db);

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new DeleteTicketTypeCommand(ticket.Id, OrganizerId, OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ShowNotEditable, ex.ErrorCode);
    }

    // =========================================================================
    // 7. ShowPreview Tests (EditorQueries)
    // =========================================================================

    [Fact]
    public async Task GetShowPreview_UnconfiguredTickets_ReturnsIssuesAndNotReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        show.AddTicketType(null, "Unconfigured Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Unconfigured);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.False(preview.IsReadyForSale);
        Assert.NotEmpty(preview.ValidationIssues);
        Assert.Contains(preview.ValidationIssues, i => i.Contains("chưa được cấu hình"));
    }

    [Fact]
    public async Task GetShowPreview_FullyConfigured_ReturnsReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(null, "GA Regular", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.GeneralAdmission);
        ticket.ConfigureSalesMode(TicketSalesMode.GeneralAdmission, null);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.True(preview.IsReadyForSale);
        Assert.Empty(preview.ValidationIssues);
    }

    [Fact]
    public async Task UpdateShowSchedule_EventNotDraft_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        db.Entry(ev).Property(e => e.Status).CurrentValue = EventStatus.Published;
        await db.SaveChangesAsync();

        var handler = new UpdateShowScheduleCommandHandler(db);
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new UpdateShowScheduleCommand(
                show.Id,
                ev.StartAt.AddDays(1).AddHours(1),
                ev.StartAt.AddDays(1).AddHours(3),
                OrganizerId,
                OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_EventNotDraft_ThrowsConflictException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "GA Regular", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        db.Entry(ev).Property(e => e.Status).CurrentValue = EventStatus.Published;
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_ActiveTicketMissingFromPayload_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var t1 = show.AddTicketType(null, "Ticket 1", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        show.AddTicketType(null, "Ticket 2", 200, 20, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.GeneralAdmission, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("toàn bộ 2 hạng vé", ex.Message);
    }

    [Fact]
    public async Task SaveShowConfiguration_ReplayMismatchedAssignments_ThrowsConflictException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var t1 = show.AddTicketType(null, "Ticket 1", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var idempotencyKey = Guid.NewGuid();

        await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: idempotencyKey,
            MapSnapshot: null,
            TicketAssignments:
            [
                new TicketAssignmentRequest(t1.Id, TicketSalesMode.GeneralAdmission, null, 10)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: idempotencyKey,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.Mapped, Guid.NewGuid(), null)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ShowConfigConflict, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveShowConfiguration_InvalidSnapshot_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var t1 = show.AddTicketType(null, "Ticket 1", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var differentVenueId = Guid.NewGuid();
        var invalidMap = CreateSampleVenueMap(differentVenueId, Guid.NewGuid(), Guid.NewGuid());

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: invalidMap,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(t1.Id, TicketSalesMode.GeneralAdmission, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveEventDraft_InvalidJsonSyntax_ThrowsValidationException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveEventDraftCommand(
                ev.Id,
                ExpectedRevision: 0,
                SchemaVersion: 1,
                DraftJson: "{ invalid json syntax: ",
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("JSON", ex.Message);
    }

    [Fact]
    public async Task SaveEventDraft_NonObjectJson_ThrowsValidationException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var handler = new SaveEventDraftCommandHandler(db);

        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveEventDraftCommand(
                ev.Id,
                ExpectedRevision: 0,
                SchemaVersion: 1,
                DraftJson: "[1, 2, 3]",
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("đối tượng JSON", ex.Message);
    }

    [Fact]
    public async Task GetShowPreview_SnapshotUnreadable_ReturnsNotReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var missingMapId = Guid.NewGuid();
        show.AssignMapVersion(missingMapId);
        show.AddTicketType(null, "GA Regular", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.GeneralAdmission);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.False(preview.IsReadyForSale);
        Assert.Contains(preview.ValidationIssues, i => i.Contains("không tồn tại hoặc dữ liệu không hợp lệ"));
    }

    [Fact]
    public async Task GetShowPreview_SeatedQuotaMismatch_ReturnsNotReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(secA, "VIP Seated", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Mapped);
        ticket.ConfigureSalesMode(TicketSalesMode.Mapped, secA);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.False(preview.IsReadyForSale);
        Assert.Contains(preview.ValidationIssues, i => i.Contains("không khớp số ghế"));
    }

    [Fact]
    public async Task GetShowPreview_GaCapacityExceedsSafetyLimit_ReturnsNotReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(secB, "GA Extra", 100, 150, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Mapped);
        ticket.ConfigureSalesMode(TicketSalesMode.Mapped, secB);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.False(preview.IsReadyForSale);
        Assert.Contains(preview.ValidationIssues, i => i.Contains("an toàn vật lý"));
    }

    [Fact]
    public async Task SaveShowConfiguration_InvalidSalesMode_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Test Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, (TicketSalesMode)99, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("không hợp lệ", ex.Message);
    }

    [Fact]
    public async Task SaveShowConfiguration_GaZeroOrNegativeOverrideCapacity_ThrowsValidationException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Test Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var ex = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: null,
                MapSnapshot: null,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 0)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ValidationError, ex.ErrorCode);
        Assert.Contains("phải lớn hơn 0", ex.Message);
    }

    [Fact]
    public async Task SaveShowConfiguration_ReplayMismatchedMapPayload_ThrowsConflictException()
    {
        var (db, mapReader, snapshotCreator) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Test Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        await db.SaveChangesAsync();

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map1 = CreateSampleVenueMap(VenueId, secA, secB);
        var map2 = map1 with { MapImageRotation = 90 };

        var handler = new SaveShowConfigurationCommandHandler(db, mapReader, snapshotCreator);
        var key = Guid.NewGuid();

        await handler.HandleAsync(new SaveShowConfigurationCommand(
            show.Id,
            ExpectedShowRevision: 1,
            IdempotencyKey: key,
            MapSnapshot: map1,
            TicketAssignments:
            [
                new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 10)
            ],
            ActorId: OrganizerId,
            OrganizationId: OrganizationId));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new SaveShowConfigurationCommand(
                show.Id,
                ExpectedShowRevision: 1,
                IdempotencyKey: key,
                MapSnapshot: map2,
                TicketAssignments:
                [
                    new TicketAssignmentRequest(ticket.Id, TicketSalesMode.GeneralAdmission, null, 10)
                ],
                ActorId: OrganizerId,
                OrganizationId: OrganizationId)));

        Assert.Equal(BusinessErrorCodes.ShowConfigConflict, ex.ErrorCode);
    }

    [Fact]
    public async Task GetShowPreview_AllocationSeatIdsMismatch_ReturnsNotReady()
    {
        var (db, mapReader, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));

        var secA = Guid.NewGuid();
        var secB = Guid.NewGuid();
        var map = CreateSampleVenueMap(VenueId, secA, secB);
        var mapId = Guid.NewGuid();
        mapReader.Seed(mapId, map);
        await new CatalogRepository(db).MaterializeLegacyShowMapAsync(show.Id, map);


        var ticket = show.AddTicketType(secA, "VIP Seated", 100, 2, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1), salesMode: TicketSalesMode.Mapped);
        ticket.ConfigureSalesMode(TicketSalesMode.Mapped, secA);
        ticket.ReplaceSeatAllocations([Guid.NewGuid(), Guid.NewGuid()]);
        await db.SaveChangesAsync();

        var queries = new EditorQueries(db, mapReader);
        var preview = await queries.GetShowPreviewAsync(new GetShowPreviewQuery(show.Id, OrganizerId, OrganizationId));

        Assert.False(preview.IsReadyForSale);
        Assert.Contains(preview.ValidationIssues, i => i.Contains("không khớp với danh sách ghế hoạt động"));
    }

    [Fact]
    public async Task DeleteShow_EventNotDraft_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        db.Entry(ev).Property(e => e.Status).CurrentValue = EventStatus.Published;
        await db.SaveChangesAsync();

        var handler = new DeleteShowCommandHandler(db);
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new DeleteShowCommand(show.Id, OrganizerId, OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
    }

    [Fact]
    public async Task DeleteTicketType_EventNotDraft_ThrowsConflictException()
    {
        var (db, _, _) = CreateHarness();
        var ev = CreateTestEvent(db);
        var show = ev.AddShow(ev.StartAt.AddDays(1), ev.StartAt.AddDays(2));
        var ticket = show.AddTicketType(null, "Test Ticket", 100, 10, 1, 5, null, null, ev.StartAt, ev.StartAt.AddDays(1));
        db.Entry(ev).Property(e => e.Status).CurrentValue = EventStatus.Published;
        await db.SaveChangesAsync();

        var handler = new DeleteTicketTypeCommandHandler(db);
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            handler.HandleAsync(new DeleteTicketTypeCommand(ticket.Id, OrganizerId, OrganizationId)));

        Assert.Equal(BusinessErrorCodes.EventNotEditable, ex.ErrorCode);
    }
}
