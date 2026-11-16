using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fixture cho EventPublishedConsumer tests — tạo schema MapDefinition + Inventory
/// trên test DB riêng (TICKETING_MAP_TEST_DB), seed layout thật (2 section: Seated + GA).
/// Dùng migrations thật để đảm bảo schema khớp production.
/// </summary>
public sealed class MapDefinitionTestFixture : IAsyncLifetime
{
    public const string ShowId = "5f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a40";
    public const string EventId = "6f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a41";
    public const string MapVersionId = "4f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a70";
    public const string VenueId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a60";
    public const string TtSeatId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a51";
    public const string TtGaId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a52";

    /// <summary>Section Seated — 2 rows × 3 seats = 6 InventoryUnits.</summary>
    public const string SeatedSectionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a61";

    /// <summary>Section GA — capacity 150.</summary>
    public const string GaSectionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a62";

    public string ConnectionString { get; private set; } =
        (Environment.GetEnvironmentVariable("TICKETING_MAP_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_map_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=50;Connection Idle Lifetime=60";

    private bool _schemaInitialized;

    public async Task InitializeAsync() => await ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetAsync()
    {
        var ddlCs = ConnectionString + ";Pooling=false";
        var invOptions = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ddlCs).Options;
        var mapOptions = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseNpgsql(ddlCs).Options;

        if (!_schemaInitialized)
        {
            await EnsureDatabaseExistsAsync();

            // Create the real schema once per fixture. Re-running migrations for
            // every test makes a class run brittle under a shared Postgres DB.
            await using (var inv = new InventoryDbContext(invOptions))
                await inv.Database.EnsureDeletedAsync();
            await using (var inv = new InventoryDbContext(invOptions))
                await inv.Database.MigrateAsync();
            await using (var map = new MapDefinitionDbContext(mapOptions))
                await map.Database.MigrateAsync();
            _schemaInitialized = true;
        }
        else
        {
            // xUnit calls the test class's IAsyncLifetime for every test, but the
            // collection fixture is shared. Clear only data so the next test starts
            // clean without dropping/recreating the database or its migrations.
            await using (var inv = new InventoryDbContext(invOptions))
                await PostgresTestDatabase.TruncateAsync(inv);
            await using (var map = new MapDefinitionDbContext(mapOptions))
                await PostgresTestDatabase.TruncateAsync(map);
        }

        // Seed layout MapDefinition: 1 Seated section (2 rows × 3 seats) + 1 GA section
        await using (var map = new MapDefinitionDbContext(mapOptions))
        {
            var seatedSectionId = Guid.Parse(SeatedSectionId);
            var gaSectionId = Guid.Parse(GaSectionId);
            var venueId = Guid.Parse(VenueId);

            map.Sections.Add(new Section
            {
                Id = seatedSectionId,
                CatalogVenueId = venueId,
                Name = "Khán đài A",
                Type = SectionType.Seated
            });
            map.Sections.Add(new Section
            {
                Id = gaSectionId,
                CatalogVenueId = venueId,
                Name = "Fanpit",
                Type = SectionType.Ga,
                GaCapacity = 150
            });

            // Row A: seats 1,2,3 | Row B: seats 1,2,3
            var rowA = new Row { Id = Guid.NewGuid(), SectionId = seatedSectionId, RowLabel = "A", DisplayOrder = 1 };
            var rowB = new Row { Id = Guid.NewGuid(), SectionId = seatedSectionId, RowLabel = "B", DisplayOrder = 2 };
            rowA.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowA.Id, SeatNumber = "1", IsActive = true });
            rowA.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowA.Id, SeatNumber = "2", IsActive = true });
            rowA.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowA.Id, SeatNumber = "3", IsActive = true });
            rowB.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowB.Id, SeatNumber = "1", IsActive = true });
            rowB.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowB.Id, SeatNumber = "2", IsActive = true });
            rowB.Seats.Add(new SeatDefinition { Id = Guid.NewGuid(), RowId = rowB.Id, SeatNumber = "3", IsActive = true });

            map.Rows.AddRange(rowA, rowB);
            var snapshot = new VenueMapDto(
                venueId,
                null,
                0,
                null,
                1,
                [
                    new MapSectionDto(
                        seatedSectionId, "Khán đài A", 1, [0, 0, 600, 0, 600, 200, 0, 200], null, null, 6,
                        [
                            new MapRowDto(rowA.Id, rowA.RowLabel, rowA.DisplayOrder, 3,
                                [.. rowA.Seats.Select(s => new MapSeatDto(s.Id, s.SeatNumber, null, null, s.IsActive))], true),
                            new MapRowDto(rowB.Id, rowB.RowLabel, rowB.DisplayOrder, 3,
                                [.. rowB.Seats.Select(s => new MapSeatDto(s.Id, s.SeatNumber, null, null, s.IsActive))], true),
                        ]),
                    new MapSectionDto(gaSectionId, "Fanpit", 0, [0, 220, 600, 220, 600, 500, 0, 500], null, 150, 0, []),
                ]);
            map.MapVersions.Add(MapVersion.Create(
                Guid.Parse(MapVersionId),
                venueId,
                1,
                1,
                JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                DateTime.UtcNow));
            await map.SaveChangesAsync();
        }
    }

    public async Task<int> CountInventoryUnitsAsync(Guid showId)
    {
        await using var db = CreateInventoryDb();
        return await db.InventoryUnits.CountAsync(u => u.ShowId == showId);
    }

    public async Task<InventoryBucket?> GetBucketAsync(Guid showId, Guid ticketTypeId)
    {
        await using var db = CreateInventoryDb();
        return await db.InventoryBuckets
            .FirstOrDefaultAsync(b => b.ShowId == showId && b.TicketTypeId == ticketTypeId);
    }

    public InventoryDbContext CreateInventoryDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ConnectionString).Options);

    public MapDefinitionDbContext CreateMapDb() =>
        new(new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseNpgsql(ConnectionString).Options);

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var dbName = builder.Database ?? "ticketing_inv_test";
        builder.Database = "postgres";

        await using var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync();
        await using var checkCmd = new NpgsqlCommand(
            "SELECT 1 FROM pg_database WHERE datname = @name", conn);
        checkCmd.Parameters.AddWithValue("name", (object)dbName);
        var exists = await checkCmd.ExecuteScalarAsync();

        if (exists is null)
        {
            var escaped = dbName.Replace("\"", "\"\"");
            await using var createCmd = new NpgsqlCommand(
                $"CREATE DATABASE \"{escaped}\"", conn);
            await createCmd.ExecuteNonQueryAsync();
        }
    }
}
