using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class SafetyMigrationPostgresTests
{
    private const string InventoryBeforeHardening = "20260926094115_AddInventoryBucketVersion";
    private const string BookingBeforeConcurrentIndexes = "20261004022524_AddHoldShowIdIndex";

    [Fact]
    public async Task SafetyMigrations_ApplyOnEmptyAndPopulatedPostgresDatabases()
    {
        var template = Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
            ?? "Host=localhost;Port=5433;Database=ticketing_test;Username=postgres;Password=postgres";
        var databaseName = "ticketing_migration_" + Guid.NewGuid().ToString("N");
        var connection = new NpgsqlConnectionStringBuilder(template)
        {
            Database = databaseName,
            Pooling = false
        }.ConnectionString;
        var admin = new NpgsqlConnectionStringBuilder(template)
        {
            Database = "postgres",
            Pooling = false
        }.ConnectionString;

        await CreateDatabaseAsync(admin, databaseName);
        try
        {
            // Empty database: this also proves EF runs CREATE INDEX CONCURRENTLY outside a transaction.
            await MigrateInventoryAsync(connection);
            await MigrateBookingAsync(connection);
            await AssertNewChecksAreInstalledButUnvalidatedAsync(connection);
            await AssertBookingIndexesAreValidAsync(connection);

            await DropDatabaseAsync(admin, databaseName);
            await CreateDatabaseAsync(admin, databaseName);

            // Existing database: build the prior schema, insert real rows, then apply the new migrations.
            await MigrateInventoryAsync(connection, InventoryBeforeHardening);
            await MigrateBookingAsync(connection, BookingBeforeConcurrentIndexes);
            var bucketId = await SeedLegacyInventoryRowsAsync(connection);
            await SeedLegacyBookingRowsAsync(connection);
            await MigrateInventoryAsync(connection);
            await MigrateBookingAsync(connection);

            await AssertNewChecksAreInstalledButUnvalidatedAsync(connection);
            await AssertBookingIndexesAreValidAsync(connection);
            await AssertLegacyRowsSurvivedAsync(connection, bucketId);

            await using (var db = CreateInventoryDb(connection))
            {
                await db.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE \"inventory_buckets\" VALIDATE CONSTRAINT \"chk_bucket_nonnegative\"");
                await db.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE \"inventory_units\" VALIDATE CONSTRAINT \"chk_inventory_unit_hold_state\"");
                await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
                    "UPDATE \"inventory_buckets\" SET \"HeldQuantity\" = -1 WHERE \"Id\" = {0}", bucketId));
            }

            await AssertNewChecksAreValidatedAsync(connection);
            await AssertNoInvalidIndexesAsync(connection);
        }
        finally
        {
            await DropDatabaseAsync(admin, databaseName);
        }
    }

    private static async Task MigrateInventoryAsync(string connection, string? target = null)
    {
        await using var db = CreateInventoryDb(connection);
        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task MigrateBookingAsync(string connection, string? target = null)
    {
        await using var db = CreateBookingDb(connection);
        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task<Guid> SeedLegacyInventoryRowsAsync(string connection)
    {
        var showId = Guid.NewGuid();
        var ticketTypeId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        var bucketId = Guid.NewGuid();
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using (var bucket = new NpgsqlCommand("""
            INSERT INTO "inventory_buckets"
                ("Id", "ShowId", "TicketTypeId", "SellableCapacity", "SoldQuantity", "HeldQuantity", "Version")
            VALUES (@id, @show, @ticket, 10, 2, 1, 0)
            """, db))
        {
            bucket.Parameters.AddWithValue("id", bucketId);
            bucket.Parameters.AddWithValue("show", showId);
            bucket.Parameters.AddWithValue("ticket", ticketTypeId);
            await bucket.ExecuteNonQueryAsync();
        }

        await using (var unit = new NpgsqlCommand("""
            INSERT INTO "inventory_units"
                ("Id", "ShowId", "TicketTypeId", "SeatDefinitionId", "RowLabel", "SeatNumber", "Status",
                 "ActiveHoldId", "HoldExpiresAt", "SoldAt", "Version")
            VALUES (@id, @show, @ticket, @seat, 'A', '1', 'Held', @hold, NOW() + INTERVAL '15 minutes', NULL, 0)
            """, db))
        {
            unit.Parameters.AddWithValue("id", Guid.NewGuid());
            unit.Parameters.AddWithValue("show", showId);
            unit.Parameters.AddWithValue("ticket", ticketTypeId);
            unit.Parameters.AddWithValue("seat", Guid.NewGuid());
            unit.Parameters.AddWithValue("hold", holdId);
            await unit.ExecuteNonQueryAsync();
        }

        return bucketId;
    }

    private static async Task SeedLegacyBookingRowsAsync(string connection)
    {
        var now = DateTime.UtcNow;
        var actorId = Guid.NewGuid();
        var holdId = Guid.NewGuid();
        await using var db = CreateBookingDb(connection);
        db.Holds.Add(new Hold
        {
            Id = holdId,
            ShowId = Guid.NewGuid(),
            ActorId = actorId,
            Status = HoldStatus.Active,
            ExpiresAt = now.AddMinutes(15),
            CreatedAt = now
        });
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            Scope = "holds:create",
            ActorId = actorId,
            KeyHash = new string('a', 64),
            RequestFingerprint = new string('b', 128),
            Status = IdempotencyStatus.Completed,
            ResourceId = holdId,
            ResponseStatus = 201,
            CreatedAt = now,
            ExpiresAt = now.AddHours(24)
        });
        await db.SaveChangesAsync();
    }

    private static async Task AssertNewChecksAreInstalledButUnvalidatedAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT conname, convalidated
            FROM pg_constraint
            WHERE conname = ANY(@names)
            """, db);
        command.Parameters.AddWithValue("names", new[]
        {
            "chk_bucket_nonnegative", "chk_inventory_unit_hold_state"
        });
        var states = new Dictionary<string, bool>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) states[reader.GetString(0)] = reader.GetBoolean(1);
        Assert.Equal(2, states.Count);
        Assert.All(states.Values, Assert.False);
    }

    private static async Task AssertNewChecksAreValidatedAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT COUNT(*) FROM pg_constraint
            WHERE conname = ANY(@names) AND convalidated
            """, db);
        command.Parameters.AddWithValue("names", new[]
        {
            "chk_bucket_nonnegative", "chk_inventory_unit_hold_state"
        });
        Assert.Equal(2L, (long)(await command.ExecuteScalarAsync())!);
    }

    private static async Task AssertBookingIndexesAreValidAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT COUNT(*) FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            WHERE c.relname::text = ANY(@names) AND i.indisvalid
            """, db);
        command.Parameters.AddWithValue("names", new[]
        {
            "IX_holds_ActorId_ShowId",
            "IX_holds_ActorId_ShowId_ExpiresAt",
            "IX_booking_idempotency_records_ExpiresAt"
        });
        Assert.Equal(3L, (long)(await command.ExecuteScalarAsync())!);
    }

    private static async Task AssertNoInvalidIndexesAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM pg_index WHERE NOT indisvalid", db);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    private static async Task AssertLegacyRowsSurvivedAsync(string connection, Guid bucketId)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var bucket = new NpgsqlCommand(
            "SELECT COUNT(*) FROM \"inventory_buckets\" WHERE \"Id\" = @id AND \"HeldQuantity\" = 1", db);
        bucket.Parameters.AddWithValue("id", bucketId);
        Assert.Equal(1L, (long)(await bucket.ExecuteScalarAsync())!);
        await using var rows = new NpgsqlCommand(
            "SELECT (SELECT COUNT(*) FROM \"inventory_units\") + (SELECT COUNT(*) FROM \"holds\") " +
            "+ (SELECT COUNT(*) FROM \"booking_idempotency_records\")", db);
        Assert.Equal(3L, (long)(await rows.ExecuteScalarAsync())!);
    }

    private static InventoryDbContext CreateInventoryDb(string connection) =>
        new(new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(connection).Options);

    private static BookingDbContext CreateBookingDb(string connection) =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(connection).Options);

    private static async Task CreateDatabaseAsync(string adminConnection, string databaseName)
    {
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
        await create.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(string adminConnection, string databaseName)
    {
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        await using (var terminate = new NpgsqlCommand(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()", admin))
        {
            terminate.Parameters.AddWithValue("name", databaseName);
            await terminate.ExecuteNonQueryAsync();
        }
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\"", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
