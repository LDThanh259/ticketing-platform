using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Options;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.MapDefinition.Domain;
using Xunit;
using Fixture = Ticketing.Catalog.Tests.Infrastructure.CatalogPostgresRaceTests.PostgresCatalogFixture;

namespace Ticketing.Catalog.Tests.Infrastructure;

[Collection("CatalogPostgresSchemas")]
public sealed class ShowMapPostgresTests
{
    private static VenueMapDto Snapshot(Guid venueId)
    {
        var seats = new[] { Guid.NewGuid(), Guid.NewGuid() };
        return new VenueMapDto(venueId, "/api/media/copied-image/download", 90, null, 42,
            [new MapSectionDto(Guid.NewGuid(), "Seats", 1, null, "#abcdef", null, 2,
                [new MapRowDto(Guid.NewGuid(), "A", 0, 2,
                    [new MapSeatDto(seats[0], "1", 10, 20, true), new MapSeatDto(seats[1], "2", 30, 20, true)])])]);
    }

    [CatalogPostgresFact]
    public async Task Save_PreservesIdentities_AcrossShows_RenumberingAndSectionMoves()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var db = fixture.CreateContext();
        var current = await db.Events.Include(e => e.Shows).SingleAsync(e => e.Id == ev.Id);
        var second = current.AddShow(current.StartAt.AddMinutes(10), current.EndAt.AddMinutes(-10));
        await db.SaveChangesAsync();
        var map = Snapshot(fixture.VenueId);
        var service = new ShowMapService(db, new StubMapVersionReader());
        var first = await service.SaveAsync(ev.Shows[0].Id, 0, map, ev.OrganizerId, ev.OrganizationId);
        await service.SaveAsync(second.Id, 0, map, ev.OrganizerId, ev.OrganizationId);
        var originalRow = first.Map.Sections[0].Rows[0];
        var reversed = first.Map with { Sections = [first.Map.Sections[0] with {
            Rows = [originalRow with { Seats = [originalRow.Seats[0] with { SeatNumber = "2" }, originalRow.Seats[1] with { SeatNumber = "1" }] }] }] };
        var saved = await service.SaveAsync(first.ShowId, 1, reversed, ev.OrganizerId, ev.OrganizationId);
        Assert.Equal(2, saved.Revision);
        Assert.Equal(4, await db.ShowMapSeats.CountAsync());
        var movedSection = new MapSectionDto(Guid.NewGuid(), "Moved", 1, null, null, null, 1,
            [new MapRowDto(Guid.NewGuid(), "B", 0, 1, [originalRow.Seats[1]])]);
        var moved = saved.Map with { Sections = [saved.Map.Sections[0] with { SeatCount = 1,
            Rows = [originalRow with { SeatCount = 1, Seats = [originalRow.Seats[0]] }] }, movedSection] };
        var final = await service.SaveAsync(first.ShowId, 2, moved, ev.OrganizerId, ev.OrganizationId);
        Assert.Equal(3, final.Revision);
        Assert.Equal(movedSection.Id, (await db.ShowMapSeats.AsNoTracking().SingleAsync(s => s.ShowId == first.ShowId && s.SeatId == originalRow.Seats[1].Id)).SectionId);
        Assert.Equal(2, (await service.GetAsync(second.Id))!.Map.Sections[0].SeatCount);
    }

    [CatalogPostgresFact]
    public async Task ConcurrentSameRevision_AllowsExactlyOneSave()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        var snapshot = Snapshot(fixture.VenueId);
        await using (var setup = fixture.CreateContext())
            await new ShowMapService(setup, new StubMapVersionReader()).SaveAsync(ev.Shows[0].Id, 0, snapshot, ev.OrganizerId, ev.OrganizationId);
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var tasks = new[] {
            Capture(() => new ShowMapService(firstDb, new StubMapVersionReader()).SaveAsync(ev.Shows[0].Id, 1,
                snapshot with { MapImageUrl = "/first" }, ev.OrganizerId, ev.OrganizationId)),
            Capture(() => new ShowMapService(secondDb, new StubMapVersionReader()).SaveAsync(ev.Shows[0].Id, 1,
                snapshot with { MapImageUrl = "/second" }, ev.OrganizerId, ev.OrganizationId)) };
        var errors = await Task.WhenAll(tasks);
        Assert.Single(errors, error => error is null);
        Assert.Single(errors, error => error is ConflictException);
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, (await verify.ShowMaps.SingleAsync()).Revision);
        Assert.Equal(3, (await verify.Shows.SingleAsync()).ConfigRevision);
    }

    [CatalogPostgresFact]
    public async Task SubmitAndMapSave_Serialize_AndPendingReviewBlocksTheLosingEdit()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: true, offline: true);
        var snapshot = Snapshot(fixture.VenueId);
        await using (var setup = fixture.CreateContext())
            await new ShowMapService(setup, new StubMapVersionReader()).SaveAsync(ev.Shows[0].Id, 0, snapshot, ev.OrganizerId, ev.OrganizationId);
        await using var publishDb = fixture.CreateContext();
        await using var editDb = fixture.CreateContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outbox = new FakeOutboxRepository { BeforeWriteAsync = _ => { entered.TrySetResult(); return release.Task; } };
        var submit = new SubmitEventCommandHandler(new CatalogRepository(publishDb), outbox,
            new CatalogOptions { AutoApproveEvents = true }, new StubMapVersionReader(), StubEventPaymentCurrencySupport.All,
            NullLogger<SubmitEventCommandHandler>.Instance);
        var publishing = submit.HandleAsync(new SubmitEventCommand(ev.Id, ev.OrganizerId, ev.OrganizationId));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var editing = Capture(() => new ShowMapService(editDb, new StubMapVersionReader()).SaveAsync(
            ev.Shows[0].Id, 1, snapshot with { MapImageUrl = "/losing-edit" }, ev.OrganizerId, ev.OrganizationId));
        release.TrySetResult();
        await publishing;
        Assert.IsType<ConflictException>(await editing);
        await using var verify = fixture.CreateContext();
        Assert.Equal(EventStatus.Published, (await verify.Events.SingleAsync()).Status);
        Assert.Equal(1, (await verify.ShowMaps.SingleAsync()).Revision);
    }

    [CatalogPostgresFact]
    public async Task ForeignKeys_RejectCrossShowAndWrongSectionAllocations()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var db = fixture.CreateContext();
        var snapshot = Snapshot(fixture.VenueId);
        var service = new ShowMapService(db, new StubMapVersionReader());
        await service.SaveAsync(ev.Shows[0].Id, 0, snapshot, ev.OrganizerId, ev.OrganizationId);
        var aggregate = await db.Events.Include(e => e.Shows).SingleAsync(e => e.Id == ev.Id);
        var show = aggregate.Shows[0];
        var sectionId = snapshot.Sections[0].Id;
        var ticket = show.AddTicketType(sectionId, "Mapped", 10, 1, 1, 1, null, null,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(30));
        await db.SaveChangesAsync();
        var seatId = snapshot.Sections[0].Rows[0].Seats[0].Id;
        var wrongSection = Guid.NewGuid();
        var foreignShow = Guid.NewGuid();
        var wrongSectionError = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO ticket_type_seat_allocations ("ShowId", "TicketTypeId", "SeatDefinitionId", "SectionId") VALUES ({show.Id}, {ticket.Id}, {seatId}, {wrongSection})"""));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, wrongSectionError.SqlState);
        var crossShowError = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO ticket_type_seat_allocations ("ShowId", "TicketTypeId", "SeatDefinitionId", "SectionId") VALUES ({foreignShow}, {ticket.Id}, {seatId}, {sectionId})"""));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, crossShowError.SqlState);
    }

    [CatalogPostgresFact]
    public async Task Migration_BackfillsTheAssignedSnapshot_AndRetainsLegacySchema()
    {
        await using var fixture = await Fixture.CreateAsync("20261107120000_AddMapShowTicketDraftAndConstraints");
        var ev = await fixture.SeedAsync(includeTicket: true, offline: true);
        var snapshot = Snapshot(fixture.VenueId);
        var versionId = Guid.NewGuid();
        await using (var maps = fixture.CreateMapContext())
        {
            maps.MapVersions.Add(MapVersion.Create(versionId, fixture.VenueId, 7, 1,
                JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), DateTime.UtcNow));
            await maps.SaveChangesAsync();
        }
        await using var db = fixture.CreateContext();
        var show = ev.Shows[0];
        var ticket = show.TicketTypes[0];
        var section = snapshot.Sections[0];
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE shows SET "MapVersionId" = {versionId} WHERE "Id" = {show.Id};
            UPDATE ticket_types SET "SalesMode" = 'Mapped', "SeatMapSectionId" = {section.Id}, "Capacity" = 2 WHERE "Id" = {ticket.Id};
            INSERT INTO ticket_type_seat_allocations ("ShowId", "TicketTypeId", "SeatDefinitionId") VALUES
                ({show.Id}, {ticket.Id}, {section.Rows[0].Seats[0].Id}), ({show.Id}, {ticket.Id}, {section.Rows[0].Seats[1].Id});
            """);
        await db.Database.MigrateAsync();
        var migrated = await new ShowMapService(db, new StubMapVersionReader()).GetAsync(show.Id);
        Assert.NotNull(migrated);
        Assert.Null(migrated.SourceVenueMapRevision); // VersionNumber is not a proven venue template revision.
        Assert.Equal(1, migrated.Revision);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(snapshot, migrated.Map));
        Assert.Equal(2, await db.ShowMapSeats.CountAsync());
        Assert.All(await db.TicketTypes.Include(t => t.SeatAllocations).ToListAsync(), t =>
            Assert.All(t.SeatAllocations, a => Assert.Equal(section.Id, a.SectionId)));
        Assert.Equal(versionId, (await db.Shows.SingleAsync()).MapVersionId);
        await using var legacy = fixture.CreateMapContext();
        Assert.Equal(1, await legacy.MapVersions.CountAsync());

        // Hardening adopts an index created by AddShowMaps. Rolling just that migration
        // back must preserve the earlier deferrable ticket/section FK and all copied data.
        await db.Database.MigrateAsync("20261128183012_AlignShowMapModelSnapshot");
        Assert.Equal(2, await db.ShowMapSeats.CountAsync());
        Assert.Equal(2, await db.Set<Ticketing.Catalog.Domain.Entities.TicketTypeSeatAllocation>().CountAsync());
        var invalidSeat = Guid.NewGuid();
        var invalidSection = Guid.NewGuid();
        var retainedForeignKey = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO ticket_type_seat_allocations ("ShowId", "TicketTypeId", "SeatDefinitionId", "SectionId") VALUES ({show.Id}, {ticket.Id}, {invalidSeat}, {invalidSection})"""));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, retainedForeignKey.SqlState);
        await db.Database.MigrateAsync();
        Assert.True(MapSnapshotEquivalence.AreEquivalent(snapshot,
            (await new ShowMapService(db, new StubMapVersionReader()).GetAsync(show.Id))!.Map));
    }

    [CatalogPostgresFact]
    public async Task CompatibilityMigration_RepairsMissingAndStalePointers_WithoutChangingShowMapsOrHistory()
    {
        await using var fixture = await Fixture.CreateAsync("20261129000223_HardenShowMapIntegrity");
        // Phần chuẩn bị dùng model EF hiện tại trên schema cũ: giữ cột TimeZone tạm tới ngay trước khi migrate.
        await fixture.SetLegacyTimeZoneColumnsAsync(add: true);
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var db = fixture.CreateContext();
        var aggregate = await db.Events.Include(e => e.Shows).SingleAsync(e => e.Id == ev.Id);
        var second = aggregate.AddShow(aggregate.StartAt.AddMinutes(10), aggregate.EndAt.AddMinutes(-10));
        await db.SaveChangesAsync();
        var snapshot = Snapshot(fixture.VenueId);
        var service = new ShowMapService(db, new StubMapVersionReader());
        await service.SaveAsync(ev.Shows[0].Id, 0, snapshot, ev.OrganizerId, ev.OrganizationId);
        await service.SaveAsync(second.Id, 0, snapshot with { MapImageRotation = 180 }, ev.OrganizerId, ev.OrganizationId);
        var staleId = Guid.NewGuid();
        await using var maps = fixture.CreateMapContext();
        maps.MapVersions.Add(MapVersion.Create(staleId, fixture.VenueId, 1, 1,
            JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), DateTime.UtcNow));
        await maps.SaveChangesAsync();
        second.AssignMapVersion(staleId);
        await db.SaveChangesAsync();
        var configRevision = second.ConfigRevision;

        await fixture.SetLegacyTimeZoneColumnsAsync(add: false);
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        var reader = new Ticketing.MapDefinition.Infrastructure.Services.DbMapVersionReader(maps);
        var shows = await db.Shows.ToListAsync();
        Assert.Equal(2, shows.Count);
        Assert.All(shows, s => Assert.NotNull(s.MapVersionId));
        Assert.DoesNotContain(shows, s => s.MapVersionId == staleId);
        foreach (var show in shows)
            Assert.True(MapSnapshotEquivalence.AreEquivalent(await service.GetMapAsync(show.Id),
                await reader.GetMapAsync(show.MapVersionId!.Value)));
        Assert.All(await db.ShowMaps.ToListAsync(), m => Assert.Equal(1, m.Revision));
        Assert.Equal(configRevision, shows.Single(s => s.Id == second.Id).ConfigRevision);
        Assert.Equal(3, await maps.MapVersions.CountAsync());
        Assert.Equal(90, (await reader.GetMapAsync(staleId))!.MapImageRotation);

        await db.Database.MigrateAsync("20261129000223_HardenShowMapIntegrity");
        await db.Database.MigrateAsync();
        Assert.Equal(3, await maps.MapVersions.CountAsync());
    }

    [CatalogPostgresFact]
    public async Task Migration_MissingAssignedSnapshot_FailsWithoutCreatingAMapFromTheVenue()
    {
        await using var fixture = await Fixture.CreateAsync("20261107120000_AddMapShowTicketDraftAndConstraints");
        var ev = await fixture.SeedAsync(includeTicket: true, offline: true);
        await using var db = fixture.CreateContext();
        var missing = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE shows SET "MapVersionId" = {missing} WHERE "Id" = {ev.Shows[0].Id}""");
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
        Assert.Contains("preflight", error.MessageText);
        Assert.Equal(missing, (await db.Shows.SingleAsync()).MapVersionId);
    }

    private static async Task<Exception?> Capture(Func<Task> action)
    {
        try { await action(); return null; }
        catch (Exception error) { return error; }
    }
}
