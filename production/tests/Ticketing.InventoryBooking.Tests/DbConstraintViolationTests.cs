using Npgsql;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class DbConstraintViolationTests
{
    private const string ConnectionString =
        "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

    private static bool IsPostgresAvailable()
    {
        try { using var conn = new NpgsqlConnection(ConnectionString); conn.Open(); return true; }
        catch { return false; }
    }

    private static string GetConnectionString() =>
        Environment.GetEnvironmentVariable("TICKETING_TEST_DB") ?? ConnectionString;

    [Fact]
    public async Task BucketCapacity_ExceedingCapacity_IsRejected()
    {
        if (!IsPostgresAvailable()) return;
        var showId = Guid.NewGuid(); var ticketTypeId = Guid.NewGuid(); var bucketId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(GetConnectionString());
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO "inventory_buckets" ("Id", "ShowId", "TicketTypeId", "SellableCapacity", "SoldQuantity", "HeldQuantity")
            VALUES (@id, @showId, @ticketTypeId, 10, 0, 0);
            """, conn))
        {
            cmd.Parameters.AddWithValue("id", bucketId);
            cmd.Parameters.AddWithValue("showId", showId);
            cmd.Parameters.AddWithValue("ticketTypeId", ticketTypeId);
            await cmd.ExecuteNonQueryAsync();
        }
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE "inventory_buckets" SET "HeldQuantity" = 8, "SoldQuantity" = 3 WHERE "Id" = @id;
                """, conn);
            cmd.Parameters.AddWithValue("id", bucketId);
            await cmd.ExecuteNonQueryAsync();
        });
        Assert.Contains("chk_bucket_capacity", ex.Message);
        await using (var cmd = new NpgsqlCommand("DELETE FROM \"inventory_buckets\" WHERE \"Id\" = @id;", conn))
        { cmd.Parameters.AddWithValue("id", bucketId); await cmd.ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task HoldItem_BothTargetsOrNeither_IsRejected()
    {
        if (!IsPostgresAvailable()) return;
        var holdId = Guid.NewGuid(); var showId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(GetConnectionString());
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO "holds" ("Id", "ShowId", "ActorId", "Status", "ExpiresAt", "CreatedAt")
            VALUES (@id, @showId, @actorId, 'Active', now() + interval '15 minutes', now());
            """, conn))
        {
            cmd.Parameters.AddWithValue("id", holdId);
            cmd.Parameters.AddWithValue("showId", showId);
            cmd.Parameters.AddWithValue("actorId", Guid.NewGuid());
            await cmd.ExecuteNonQueryAsync();
        }
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO "hold_items" ("Id", "HoldId", "InventoryUnitId", "BucketId", "Quantity")
                VALUES (@id, @holdId, NULL, NULL, 1);
                """, conn);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("holdId", holdId);
            await cmd.ExecuteNonQueryAsync();
        });
        Assert.Contains("chk_hold_item_target", ex.Message);
        await using (var cmd = new NpgsqlCommand("DELETE FROM \"holds\" WHERE \"Id\" = @id;", conn))
        { cmd.Parameters.AddWithValue("id", holdId); await cmd.ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task HoldItem_DuplicateBucketInSameHold_IsRejected()
    {
        if (!IsPostgresAvailable()) return;
        var holdId = Guid.NewGuid(); var showId = Guid.NewGuid(); var bucketId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(GetConnectionString());
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO "holds" ("Id", "ShowId", "ActorId", "Status", "ExpiresAt", "CreatedAt")
            VALUES (@id, @showId, @actorId, 'Active', now() + interval '15 minutes', now());
            """, conn))
        {
            cmd.Parameters.AddWithValue("id", holdId);
            cmd.Parameters.AddWithValue("showId", showId);
            cmd.Parameters.AddWithValue("actorId", Guid.NewGuid());
            await cmd.ExecuteNonQueryAsync();
        }
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO "hold_items" ("Id", "HoldId", "InventoryUnitId", "BucketId", "Quantity")
            VALUES (@id, @holdId, NULL, @bucketId, 2);
            """, conn))
        {
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("holdId", holdId);
            cmd.Parameters.AddWithValue("bucketId", bucketId);
            await cmd.ExecuteNonQueryAsync();
        }
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO "hold_items" ("Id", "HoldId", "InventoryUnitId", "BucketId", "Quantity")
                VALUES (@id, @holdId, NULL, @bucketId, 3);
                """, conn);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("holdId", holdId);
            cmd.Parameters.AddWithValue("bucketId", bucketId);
            await cmd.ExecuteNonQueryAsync();
        });
        Assert.Contains("IX_hold_items_HoldId_BucketId", ex.Message);
        await using (var cmd = new NpgsqlCommand("DELETE FROM \"holds\" WHERE \"Id\" = @id;", conn))
        { cmd.Parameters.AddWithValue("id", holdId); await cmd.ExecuteNonQueryAsync(); }
    }

    [Fact]
    public async Task MapSection_GaWithoutCapacity_IsRejected()
    {
        if (!IsPostgresAvailable()) return;
        var sectionId = Guid.NewGuid(); var venueId = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(GetConnectionString());
        await conn.OpenAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO "map_sections" ("Id", "CatalogVenueId", "Name", "Type", "GaCapacity")
                VALUES (@id, @venueId, 'Fanpit', 'Ga', NULL);
                """, conn);
            cmd.Parameters.AddWithValue("id", sectionId);
            cmd.Parameters.AddWithValue("venueId", venueId);
            await cmd.ExecuteNonQueryAsync();
        });
        Assert.Contains("chk_section_type_capacity", ex.Message);
    }

    [Fact]
    public async Task InventoryUnit_DuplicateSeatPerShow_IsRejected()
    {
        if (!IsPostgresAvailable()) return;
        var showId = Guid.NewGuid(); var seatDefId = Guid.NewGuid(); var ticketTypeId = Guid.NewGuid();
        var unitId1 = Guid.NewGuid(); var unitId2 = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(GetConnectionString());
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO "inventory_units" ("Id", "ShowId", "TicketTypeId", "SeatDefinitionId", "RowLabel", "SeatNumber", "Status", "Version")
            VALUES (@id, @showId, @ticketTypeId, @seatDefId, 'A', '1', 'Available', 0);
            """, conn))
        {
            cmd.Parameters.AddWithValue("id", unitId1);
            cmd.Parameters.AddWithValue("showId", showId);
            cmd.Parameters.AddWithValue("ticketTypeId", ticketTypeId);
            cmd.Parameters.AddWithValue("seatDefId", seatDefId);
            await cmd.ExecuteNonQueryAsync();
        }
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO "inventory_units" ("Id", "ShowId", "TicketTypeId", "SeatDefinitionId", "RowLabel", "SeatNumber", "Status", "Version")
                VALUES (@id, @showId, @ticketTypeId, @seatDefId, 'A', '1', 'Available', 0);
                """, conn);
            cmd.Parameters.AddWithValue("id", unitId2);
            cmd.Parameters.AddWithValue("showId", showId);
            cmd.Parameters.AddWithValue("ticketTypeId", ticketTypeId);
            cmd.Parameters.AddWithValue("seatDefId", seatDefId);
            await cmd.ExecuteNonQueryAsync();
        });
        Assert.Contains("IX_inventory_units_ShowId_SeatDefinitionId", ex.Message);
        await using (var cmd = new NpgsqlCommand("DELETE FROM \"inventory_units\" WHERE \"Id\" = @id;", conn))
        { cmd.Parameters.AddWithValue("id", unitId1); await cmd.ExecuteNonQueryAsync(); }
    }
}
