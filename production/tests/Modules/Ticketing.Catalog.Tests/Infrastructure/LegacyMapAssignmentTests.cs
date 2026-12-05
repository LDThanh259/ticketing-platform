using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Api.Controllers;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Application.Queries;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Models.Responses;
using Ticketing.Infrastructure.Auth;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Services;
using Xunit;
using Fixture = Ticketing.Catalog.Tests.Infrastructure.CatalogPostgresRaceTests.PostgresCatalogFixture;

namespace Ticketing.Catalog.Tests.Infrastructure;

[Collection("CatalogPostgresSchemas")]
public sealed class LegacyMapAssignmentTests
{
    [CatalogPostgresFact]
    public async Task ConfigurationAndDuplicate_ExposeRealSnapshotsWithoutChangingVenueTemplate()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: true, offline: true);
        await using var maps = fixture.CreateMapContext();
        await using var db = fixture.CreateContext();
        var reader = new DbMapVersionReader(maps);
        var service = new ShowMapService(db, reader, snapshots: new MapSnapshotCreator(maps));
        var handler = new SaveShowConfigurationCommandHandler(db, service);
        var show = ev.Shows[0];
        var snapshot = Snapshot(fixture.VenueId);
        var assignment = new TicketAssignmentRequest(show.TicketTypes[0].Id,
            TicketSalesMode.Mapped, snapshot.Sections[0].Id, 10);
        var first = await handler.HandleAsync(new SaveShowConfigurationCommand(show.Id,
            show.ConfigRevision, Guid.NewGuid(), snapshot, [assignment], ev.OrganizerId, ev.OrganizationId));

        Assert.NotNull(first.MapVersionId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(snapshot,
            await reader.GetMapAsync(first.MapVersionId!.Value)));
        var unchanged = await handler.HandleAsync(new SaveShowConfigurationCommand(show.Id,
            first.ConfigRevision, Guid.NewGuid(), snapshot, [assignment], ev.OrganizerId, ev.OrganizationId));
        Assert.Equal(first.MapVersionId, unchanged.MapVersionId);
        var changedSnapshot = snapshot with { Sections = [snapshot.Sections[0] with { GaCapacity = 50 }] };
        var changed = await handler.HandleAsync(new SaveShowConfigurationCommand(show.Id,
            unchanged.ConfigRevision, Guid.NewGuid(), changedSnapshot, [assignment], ev.OrganizerId, ev.OrganizationId));
        Assert.NotEqual(first.MapVersionId, changed.MapVersionId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(changedSnapshot,
            await reader.GetMapAsync(changed.MapVersionId!.Value)));
        Assert.Equal(25, (await reader.GetMapAsync(first.MapVersionId!.Value))!.Sections[0].GaCapacity);

        var duplicateId = await new EventObjectDuplicator(new CatalogRepository(db), service)
            .DuplicateAsync(ev.Id, ev.OrganizerId, ev.OrganizationId);
        var duplicate = await db.Events.Include(e => e.Shows).SingleAsync(e => e.Id == duplicateId);
        var duplicateShow = duplicate.Shows.Single();
        Assert.NotNull(duplicateShow.MapVersionId);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(changedSnapshot,
            await reader.GetMapAsync(duplicateShow.MapVersionId!.Value)));
        Assert.True(MapSnapshotEquivalence.AreEquivalent(changedSnapshot,
            (await service.GetAsync(duplicateShow.Id))!.Map));
        Assert.Equal(duplicateId, (await maps.MapVersions.AsNoTracking()
            .SingleAsync(m => m.Id == duplicateShow.MapVersionId!.Value)).SourceEventId);
        Assert.Empty(await maps.Sections.ToListAsync());
        Assert.Empty(await maps.VenueMapImages.ToListAsync());
    }

    [CatalogPostgresFact]
    public async Task LegacyAssignment_ReturnsReadableSnapshot_AndMaterializesIndependentShowMap()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var maps = fixture.CreateMapContext();
        var versionId = Guid.NewGuid();
        var snapshot = Snapshot(fixture.VenueId);
        maps.MapVersions.Add(MapVersion.Create(versionId, fixture.VenueId, 1, 1,
            JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)), DateTime.UtcNow));
        await maps.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var reader = new DbMapVersionReader(maps);
        var service = new ShowMapService(db, reader);
        var repository = new CatalogRepository(db);
        var handler = new AssignMapVersionCommandHandler(repository, reader, service);
        var controller = Controller(ev.OrganizerId, ev.OrganizationId, repository, service);

        var result = await controller.AssignMapVersion(ev.Shows[0].Id,
            new AssignMapVersionRequest { MapVersionId = versionId }, handler, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ApiResponse<ShowDto>>(ok.Value);
        Assert.True(response.Success);
        Assert.Equal(versionId, response.Data!.MapVersionId);
        // Main's existing map editor does not refresh this token after assignment.
        Assert.Equal(ev.Shows[0].ConfigRevision, response.Data.ConfigRevision);
        var readable = await reader.GetMapAsync(response.Data.MapVersionId!.Value);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(snapshot, readable));
        var ownMap = await service.GetAsync(ev.Shows[0].Id);
        Assert.NotNull(ownMap);
        Assert.True(MapSnapshotEquivalence.AreEquivalent(snapshot, ownMap.Map));
        var editor = await new EditorQueries(db, reader, service)
            .GetEventEditorAsync(new GetEventEditorQuery(ev.Id, ev.OrganizerId, ev.OrganizationId));
        Assert.Equal(versionId, editor.Shows.Single().MapVersionId);

    }

    [CatalogPostgresFact]
    public async Task ProductionHandler_RejectsExistingInventory_WithoutAssigningOrCreatingMap()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var maps = fixture.CreateMapContext();
        await using var db = fixture.CreateContext();
        var reader = new DbMapVersionReader(maps);
        var service = new ShowMapService(db, reader, inventory: new ExistingInventory());
        var handler = new AssignMapVersionCommandHandler(new CatalogRepository(db), reader, service);

        await Assert.ThrowsAsync<ConflictException>(() => handler.HandleAsync(new AssignMapVersionCommand(
            ev.Shows[0].Id, ev.OrganizerId, Guid.NewGuid(), ev.OrganizationId)));

        Assert.Empty(await db.ShowMaps.ToListAsync());
        Assert.Null((await db.Shows.SingleAsync()).MapVersionId);
    }

    [CatalogPostgresFact]
    public async Task ProductionHandler_RejectsAnotherOrganization_WithoutCreatingMap()
    {
        await using var fixture = await Fixture.CreateAsync();
        var ev = await fixture.SeedAsync(includeTicket: false, offline: true);
        await using var maps = fixture.CreateMapContext();
        await using var db = fixture.CreateContext();
        var reader = new DbMapVersionReader(maps);
        var service = new ShowMapService(db, reader);
        var handler = new AssignMapVersionCommandHandler(new CatalogRepository(db), reader, service);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.HandleAsync(new AssignMapVersionCommand(
            ev.Shows[0].Id, ev.OrganizerId, Guid.NewGuid(), Guid.NewGuid())));

        Assert.Empty(await db.ShowMaps.ToListAsync());
        Assert.Null((await db.Shows.SingleAsync()).MapVersionId);
    }

    private static VenueMapDto Snapshot(Guid venueId) => new(venueId, null, 0, null, 0,
        [new MapSectionDto(Guid.NewGuid(), "GA", (int)MapSectionType.Ga, null, null, 25, 0, [])]);

    private static ShowsController Controller(Guid actorId, Guid organizationId,
        CatalogRepository repository, ShowMapService service)
    {
        var controller = new ShowsController(new CurrentUser(actorId), repository, service,
            NullLogger<ShowsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers[OrganizationContext.HeaderName] = organizationId.ToString();
        return controller;
    }

    private sealed class ExistingInventory : IShowInventoryUsageProbe
    {
        public Task<bool> HasInventoryAsync(Guid showId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private sealed class CurrentUser(Guid userId) : ICurrentUserContext
    {
        public Guid? UserId => userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public bool HasRole(string role) => false;
    }
}
