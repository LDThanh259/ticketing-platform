using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

public sealed class ShowMapServiceTests
{
    private static readonly Guid VenueId = Guid.NewGuid();
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private static CatalogDbContext NewDb()
    {
        var db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase($"show-map-tests-{Guid.NewGuid():N}")
            .Options);
        db.Venues.Add(Venue.Create("Show Map Hall", null, null, null, null, OrganizerId, OrganizationId, VenueId));
        db.SaveChanges();
        return db;
    }

    private static Event NewDraft(Guid venueId)
    {
        var ev = Event.Create(
            "Show map", null, null, EventMode.Offline, venueId, Guid.NewGuid(), null,
            null, null, null, null, null, null, null, null, null, null, null, null,
            OrganizerId, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(2), organizationId: OrganizationId);
        ev.AddShow(DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(2));
        return ev;
    }

    private static VenueMapDto Snapshot(Guid venueId, int capacity = 100)
    {
        var sectionId = Guid.NewGuid();
        return new VenueMapDto(
            venueId,
            "/api/media/x/download",
            0,
            null,
            0,
            [
                new MapSectionDto(sectionId, "GA", (int)MapSectionType.Ga, null, null, capacity, 0, [])
            ]);
    }

    [Fact]
    public async Task Save_CreatesShowMap_AndSecondSaveIncrementsRevision()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var show = ev.Shows.Single();
        var service = new ShowMapService(db, new StubMapVersionReader());

        var first = await service.SaveAsync(show.Id, 0, Snapshot(VenueId), ev.OrganizerId, ev.OrganizationId);
        var updated = first.Map with { Sections = [first.Map.Sections[0] with { GaCapacity = 50 }] };
        var second = await service.SaveAsync(show.Id, first.Revision, updated, ev.OrganizerId, ev.OrganizationId);

        Assert.Equal(1, first.Revision);
        Assert.Equal(2, second.Revision);
        Assert.Equal(50, second.Map.Sections[0].GaCapacity);
        Assert.Single(db.ShowMaps.ToList());
    }

    [Fact]
    public async Task Save_WhenPublished_IsRejected()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        ev.Shows[0].AddTicketType(null, "GA", 100, 10, 1, 5, null, null,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddDays(1));
        ev.SubmitForReview(autoApprove: true, now: DateTime.UtcNow);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var service = new ShowMapService(db, new StubMapVersionReader());

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveAsync(ev.Shows.Single().Id, 0, Snapshot(VenueId), ev.OrganizerId, ev.OrganizationId));
    }

    [Fact]
    public async Task Save_StaleRevision_IsRejected()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var show = ev.Shows.Single();
        var service = new ShowMapService(db, new StubMapVersionReader());
        await service.SaveAsync(show.Id, 0, Snapshot(VenueId), ev.OrganizerId, ev.OrganizationId);

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SaveAsync(show.Id, 0, Snapshot(VenueId), ev.OrganizerId, ev.OrganizationId));
    }

    [Fact]
    public async Task TwoShows_CopySameTemplate_KeepImagesAndEditsIndependent()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        ev.AddShow(DateTime.UtcNow.AddDays(1), DateTime.UtcNow.AddDays(1).AddHours(3));
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var template = Snapshot(VenueId) with { Version = 17, MapImageRotation = 90 };
        var reader = new StubMapVersionReader();
        var templateId = Guid.NewGuid();
        reader.Seed(templateId, template);
        var service = new ShowMapService(db, reader);
        var first = await service.InitializeFromVenueTemplateAsync(ev.Shows[0].Id, OrganizerId, OrganizationId);
        var second = await service.InitializeFromVenueTemplateAsync(ev.Shows[1].Id, OrganizerId, OrganizationId);
        Assert.Equal(1, first.Revision);
        Assert.Equal(17, first.SourceVenueMapRevision);
        reader.Seed(templateId, template with { MapImageUrl = "/changed-template", Version = 18 });
        await service.SaveAsync(first.ShowId, 1, first.Map with { MapImageUrl = "/show-one", MapImageRotation = 180 }, OrganizerId, OrganizationId);
        var stillSecond = await service.GetAsync(second.ShowId);
        Assert.Equal(template.MapImageUrl, stillSecond!.Map.MapImageUrl);
        Assert.Equal(90, stillSecond.Map.MapImageRotation);
        Assert.Equal(2, await db.ShowMapSections.CountAsync());
        Assert.Equal(2, await db.ShowMapImages.CountAsync());
    }

    [Fact]
    public async Task PendingReview_BlocksMapTemplateAndDraftWrites_RejectingReopensMap()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        ev.Shows[0].AddTicketType(null, "GA", 10, 10, 1, 5, null, null,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddDays(1));
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var reader = new StubMapVersionReader();
        reader.Seed(Guid.NewGuid(), Snapshot(VenueId));
        var service = new ShowMapService(db, reader);
        var saved = await service.InitializeFromVenueTemplateAsync(ev.Shows[0].Id, OrganizerId, OrganizationId);
        ev.SubmitForReview(autoApprove: false);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() => service.SaveAsync(saved.ShowId, saved.Revision, saved.Map, OrganizerId, OrganizationId));
        await Assert.ThrowsAsync<ConflictException>(() => service.InitializeFromVenueTemplateAsync(saved.ShowId, OrganizerId, OrganizationId, expectedRevision: saved.Revision));
        await Assert.ThrowsAsync<ConflictException>(() => new Ticketing.Catalog.Application.Commands.SaveEventDraftCommandHandler(db)
            .HandleAsync(new(ev.Id, 0, 1, "{}", OrganizerId, OrganizationId)));
        ev.RejectReview("Sửa lại map");
        await db.SaveChangesAsync();
        var updated = await service.SaveAsync(saved.ShowId, saved.Revision, saved.Map, OrganizerId, OrganizationId);
        Assert.Equal(saved.Revision + 1, updated.Revision);
    }

    [Fact]
    public async Task ReplacingTemplate_RequiresLatestRevision_AndClearsTicketBindings()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var reader = new StubMapVersionReader();
        var templateId = Guid.NewGuid();
        var template = Snapshot(VenueId);
        reader.Seed(templateId, template);
        var service = new ShowMapService(db, reader);
        var saved = await service.InitializeFromVenueTemplateAsync(ev.Shows[0].Id, OrganizerId, OrganizationId);
        var ticket = ev.Shows[0].AddTicketType(template.Sections[0].Id, "Mapped GA", 10, 10, 1, 5,
            null, null, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddDays(1));
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() => service.InitializeFromVenueTemplateAsync(saved.ShowId, OrganizerId, OrganizationId));
        Assert.Equal(TicketSalesMode.Mapped, ticket.SalesMode);
        reader.Seed(templateId, Snapshot(VenueId, 50) with { Version = 2 });
        var replacement = await service.InitializeFromVenueTemplateAsync(saved.ShowId, OrganizerId, OrganizationId, expectedRevision: saved.Revision);
        Assert.Equal(2, replacement.Revision);
        Assert.Equal(TicketSalesMode.Unconfigured, ticket.SalesMode);
        Assert.Null(ticket.SeatMapSectionId);
        Assert.Empty(ticket.SeatAllocations);
        Assert.DoesNotContain(db.ShowMapSections, s => s.SectionId == template.Sections[0].Id);
    }

    [Fact]
    public async Task LegacyVersionPointer_IsNeverAReadFallback()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        var versionId = Guid.NewGuid();
        ev.Shows[0].AssignMapVersion(versionId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var reader = new StubMapVersionReader();
        reader.Seed(versionId, Snapshot(VenueId));
        Assert.Null(await new ShowMapService(db, reader).GetAsync(ev.Shows[0].Id));
        Assert.Null(await new CatalogRepository(db, reader).GetShowMapAsync(ev.Shows[0].Id));
    }

    [Fact]
    public async Task CorruptRelationalProjection_IsRejectedBeforePublishing()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var service = new ShowMapService(db, new StubMapVersionReader());
        await service.SaveAsync(ev.Shows[0].Id, 0, Snapshot(VenueId), OrganizerId, OrganizationId);
        var section = await db.ShowMapSections.SingleAsync();
        db.Entry(section).Property(x => x.Name).CurrentValue = "Corrupted";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() => service.GetAsync(ev.Shows[0].Id));
    }

    [Fact]
    public async Task Save_KeepsLegacySnapshotReadable_ReusesEquivalentContent_AndReplacesChangedContent()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var reader = new StubMapVersionReader();
        var creator = new StubMapSnapshotCreator { MapReader = reader };
        var service = new ShowMapService(db, reader, snapshots: creator);
        var show = ev.Shows.Single();
        var first = await service.SaveAsync(show.Id, 0, Snapshot(VenueId), OrganizerId, OrganizationId);
        var firstVersionId = Assert.IsType<Guid>(show.MapVersionId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(first.Map, await reader.GetMapAsync(firstVersionId)));
        await service.SaveAsync(show.Id, first.Revision, first.Map, OrganizerId, OrganizationId);
        Assert.Equal(firstVersionId, show.MapVersionId);
        Assert.Single(creator.Calls);
        var changed = await service.SaveAsync(show.Id, 2,
            first.Map with { MapImageRotation = 90 }, OrganizerId, OrganizationId);
        Assert.NotEqual(firstVersionId, show.MapVersionId);
        Assert.Equal(2, creator.Calls.Count);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(changed.Map, await reader.GetMapAsync(show.MapVersionId!.Value)));
        Assert.Equal(0, (await reader.GetMapAsync(firstVersionId))!.MapImageRotation);
        var calls = creator.Calls.Count;
        await Assert.ThrowsAsync<ConflictException>(() => service.SaveAsync(show.Id, 1,
            first.Map, OrganizerId, OrganizationId));
        Assert.Equal(calls, creator.Calls.Count);
    }

    [Fact]
    public async Task DuplicateEvent_CopiesMapsToNewShowIds_InOneSave()
    {
        await using var db = NewDb();
        var ev = NewDraft(VenueId);
        db.Events.Add(ev);
        await db.SaveChangesAsync();
        var reader = new StubMapVersionReader();
        var creator = new StubMapSnapshotCreator { MapReader = reader };
        var service = new ShowMapService(db, reader, snapshots: creator);
        var map = await service.SaveAsync(ev.Shows[0].Id, 0, Snapshot(VenueId), OrganizerId, OrganizationId);
        var repository = new CatalogRepository(db);
        var duplicateId = await new Ticketing.Catalog.Application.Commands.EventObjectDuplicator(repository, service)
            .DuplicateAsync(ev.Id, OrganizerId, OrganizationId);
        var duplicate = (await repository.GetEventByIdAsync(duplicateId))!;
        Assert.NotEqual(ev.Shows[0].Id, duplicate.Shows[0].Id);
        var copy = await service.GetAsync(duplicate.Shows[0].Id);
        Assert.NotNull(copy);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(map.Map, copy.Map));
        var copyVersionId = Assert.IsType<Guid>(duplicate.Shows[0].MapVersionId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(copy.Map, await reader.GetMapAsync(copyVersionId)));
        Assert.Equal(duplicate.Id, creator.ExistingSnapshots[copyVersionId].SourceEventId);
        Assert.Equal(2, await db.ShowMaps.CountAsync());
    }
}
