using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Persistence.Migrations;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Persistence.Migrations;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

public sealed class MapShowTicketPersistenceTests
{
    // =========================================================================
    // 1. Migration Operation Structure Tests (Reflection)
    // =========================================================================

    [Fact]
    public void CatalogMigration_PreflightsDuplicates_BeforeApplyingConditionalUniqueIndex()
    {
        var migration = new AddMapShowTicketDraftAndConstraints();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(AddMapShowTicketDraftAndConstraints).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("AddMapShowTicketDraftAndConstraints.Up not found.");

        up.Invoke(migration, new object[] { builder });

        var operations = builder.Operations.ToList();

        // Kiểm tra lệnh SQL preflight duplicate
        var sqlOps = operations.OfType<SqlOperation>().ToList();
        Assert.NotEmpty(sqlOps);
        var preflight = sqlOps.First();
        Assert.Contains("duplicate_count", preflight.Sql, StringComparison.Ordinal);
        Assert.Contains("\"Status\" <> 'Closed'", preflight.Sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION", preflight.Sql, StringComparison.Ordinal);

        // Kiểm tra Index tạo sau preflight
        var preflightIndex = operations.IndexOf(preflight);
        var createIndex = operations.OfType<CreateIndexOperation>().Single(op => op.Name == "IX_ticket_types_ShowId_SeatMapSectionId");
        var createIndexPos = operations.IndexOf(createIndex);
        Assert.True(createIndexPos > preflightIndex, "Unique Index must be created AFTER preflight duplicate check.");

        Assert.True(createIndex.IsUnique);
        Assert.Equal(new[] { "ShowId", "SeatMapSectionId" }, createIndex.Columns);
        Assert.Equal("\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'", createIndex.Filter);

        // Kiểm tra cột ConfigRevision
        var addConfigRev = operations.OfType<AddColumnOperation>().Single(op => op.Table == "shows" && op.Name == "ConfigRevision");
        Assert.False(addConfigRev.IsNullable);
        Assert.Equal(1, addConfigRev.DefaultValue);

        // Kiểm tra cột SalesMode & PlannedCapacity
        var addSalesMode = operations.OfType<AddColumnOperation>().Single(op => op.Table == "ticket_types" && op.Name == "SalesMode");
        Assert.False(addSalesMode.IsNullable);
        Assert.Equal("Unconfigured", addSalesMode.DefaultValue);

        var addPlannedCap = operations.OfType<AddColumnOperation>().Single(op => op.Table == "ticket_types" && op.Name == "PlannedCapacity");
        Assert.True(addPlannedCap.IsNullable);

        // Kiểm tra bảng event_drafts
        var createDraftTable = operations.OfType<CreateTableOperation>().Single(op => op.Name == "event_drafts");
        Assert.Equal("EventId", createDraftTable.PrimaryKey!.Columns.Single());
        Assert.Contains(createDraftTable.Columns, c => c.Name == "VenueId");
        Assert.Contains(createDraftTable.Columns, c => c.Name == "DraftJson" && c.ColumnType == "jsonb");
        Assert.Contains(createDraftTable.Columns, c => c.Name == "Revision");
        Assert.Contains(createDraftTable.Columns, c => c.Name == "SchemaVersion");
    }

    [Fact]
    public void MapDefinitionMigration_AddsSourceEventIdAndIndex()
    {
        var migration = new AddMapVersionSourceEventId();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(AddMapVersionSourceEventId).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("AddMapVersionSourceEventId.Up not found.");

        up.Invoke(migration, new object[] { builder });

        var operations = builder.Operations.ToList();

        var addCol = operations.OfType<AddColumnOperation>().Single(op => op.Table == "map_versions" && op.Name == "SourceEventId");
        Assert.True(addCol.IsNullable);

        var createIdx = operations.OfType<CreateIndexOperation>().Single(op => op.Table == "map_versions" && op.Name == "IX_map_versions_SourceEventId");
        Assert.Equal(new[] { "SourceEventId" }, createIdx.Columns);
    }

    // =========================================================================
    // 2. DbContext EF Core Model Configuration Tests
    // =========================================================================

    [Fact]
    public void CatalogDbContext_ModelSnapshot_EnforcesConditionalUniqueIndexOnActiveLinks()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        using var db = new CatalogDbContext(options);
        var model = db.Model;

        var ticketTypeEntity = model.FindEntityType(typeof(TicketType))!;
        var index = ticketTypeEntity.GetIndexes()
            .FirstOrDefault(idx => idx.Properties.Select(p => p.Name).SequenceEqual(new[] { "ShowId", "SeatMapSectionId" }));

        Assert.NotNull(index);
        Assert.True(index.IsUnique, "Index on (ShowId, SeatMapSectionId) MUST be configured as Unique in CatalogDbContext.");
        Assert.Equal("\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'", index.GetFilter());

        // Kiểm tra Show.ConfigRevision
        var showEntity = model.FindEntityType(typeof(Show))!;
        var configRevProp = showEntity.FindProperty("ConfigRevision")!;
        Assert.NotNull(configRevProp);
        Assert.False(configRevProp.IsNullable);

        // Kiểm tra EventDraft
        var draftEntity = model.FindEntityType(typeof(EventDraft))!;
        Assert.NotNull(draftEntity);
        Assert.Equal("EventId", draftEntity.FindPrimaryKey()!.Properties.Single().Name);
        var revisionProp = draftEntity.FindProperty("Revision")!;
        Assert.NotNull(revisionProp);
        Assert.True(revisionProp.IsConcurrencyToken);
    }

    [Fact]
    public async Task EventDraft_ConcurrentUpdatesAcrossTwoDbContexts_ThrowsDbUpdateConcurrencyException()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        var eventId = Guid.NewGuid();
        var venueId = Guid.NewGuid();

        // Seed an event and draft
        using (var seedDb = new CatalogDbContext(options))
        {
            var evt = Event.Create(
                "Concurrency Test Event",
                "Description",
                "music",
                EventMode.Offline,
                venueId,
                bannerMediaId: null,
                bannerMobileMediaId: null,
                deliveryMode: "eticket",
                refundPolicy: "standard",
                supportContactName: "Support",
                supportContactPhone: "0123456789",
                seoKeywords: "test",
                bankName: "Bank",
                bankAccountNumber: "123456",
                bankAccountHolder: "Holder",
                bankBranch: "Branch",
                organizerName: "Org",
                organizerInfo: "Info",
                organizerLogoMediaId: null,
                organizerId: Guid.NewGuid(),
                startAt: DateTime.UtcNow.AddDays(10),
                endAt: DateTime.UtcNow.AddDays(10).AddHours(2),
                organizationId: Guid.NewGuid(),
                id: eventId,
                currency: "VND");

            seedDb.Events.Add(evt);
            var draft = EventDraft.Create(eventId, venueId, "{\"initial\":1}", Guid.NewGuid());
            seedDb.EventDrafts.Add(draft);
            await seedDb.SaveChangesAsync();
        }

        // Two DbContext instances read the same revision 1 concurrently
        using var db1 = new CatalogDbContext(options);
        using var db2 = new CatalogDbContext(options);

        var draftInDb1 = await db1.EventDrafts.FindAsync(eventId);
        var draftInDb2 = await db2.EventDrafts.FindAsync(eventId);

        Assert.NotNull(draftInDb1);
        Assert.NotNull(draftInDb2);
        Assert.Equal(1, draftInDb1.Revision);
        Assert.Equal(1, draftInDb2.Revision);

        // db1 updates and saves revision 2 successfully
        draftInDb1.Update("{\"db1\":true}", Guid.NewGuid(), expectedRevision: 1);
        await db1.SaveChangesAsync();

        // db2 attempts to update and save from its read revision 1
        draftInDb2.Update("{\"db2\":true}", Guid.NewGuid(), expectedRevision: 1);

        // EF Core must throw DbUpdateConcurrencyException due to IsConcurrencyToken() on Revision
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () =>
        {
            await db2.SaveChangesAsync();
        });
    }

    [Fact]
    public void MapDefinitionDbContext_ModelSnapshot_ConfiguresSourceEventIdIndex()
    {
        var options = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        using var db = new MapDefinitionDbContext(options);
        var model = db.Model;

        var mapVersionEntity = model.FindEntityType(typeof(Ticketing.MapDefinition.Domain.MapVersion))!;
        var prop = mapVersionEntity.FindProperty("SourceEventId");
        Assert.NotNull(prop);
        Assert.True(prop.IsNullable);

        var index = mapVersionEntity.GetIndexes()
            .FirstOrDefault(idx => idx.Properties.Select(p => p.Name).SequenceEqual(new[] { "SourceEventId" }));
        Assert.NotNull(index);
    }
}
