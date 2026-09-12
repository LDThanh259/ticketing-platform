using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.MapDefinition.Domain;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fixture cho EventPublishedConsumer tests — tạo schema MapDefinition + Inventory
/// trên cùng test DB (ticketing_inv_test), seed layout thật (2 section: Seated + GA).
/// Dùng migrations thật để đảm bảo schema khớp production.
/// </summary>
public sealed class MapDefinitionTestFixture : IAsyncLifetime
{
    public const string ShowId = "5f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a40";
    public const string EventId = "6f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a41";
    public const string TtSeatId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a51";
    public const string TtGaId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a52";

    /// <summary>Section Seated — 2 rows × 3 seats = 6 InventoryUnits.</summary>
    public const string SeatedSectionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a61";

    /// <summary>Section GA — capacity 150.</summary>
    public const string GaSectionId = "7f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a62";

    public string ConnectionString { get; private set; } =
        (Environment.GetEnvironmentVariable("TICKETING_INV_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_inv_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=50;Connection Idle Lifetime=60";

    public async Task InitializeAsync() => await ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetAsync()
    {
        await EnsureDatabaseExistsAsync();

        var ddlCs = ConnectionString + ";Pooling=false";
        var invOptions = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ddlCs).Options;
        var mapOptions = new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseNpgsql(ddlCs).Options;

        // Xoá DB rồi tạo schema bằng migrations thật của cả 2 module
        await using (var inv = new InventoryDbContext(invOptions))
            await inv.Database.EnsureDeletedAsync();

        await using (var inv = new InventoryDbContext(invOptions))
            await inv.Database.MigrateAsync();
        await using (var map = new MapDefinitionDbContext(mapOptions))
            await map.Database.MigrateAsync();

        // Seed layout MapDefinition: 1 Seated section (2 rows × 3 seats) + 1 GA section
        await using (var map = new MapDefinitionDbContext(mapOptions))
        {
            var seatedSectionId = Guid.Parse(SeatedSectionId);
            var gaSectionId = Guid.Parse(GaSectionId);

            map.Sections.Add(new Section
            {
                Id = seatedSectionId,
                CatalogVenueId = Guid.NewGuid(),
                Name = "Khán đài A",
                Type = SectionType.Seated
            });
            map.Sections.Add(new Section
            {
                Id = gaSectionId,
                CatalogVenueId = Guid.NewGuid(),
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
