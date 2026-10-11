using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fixture dùng Postgres thật cho concurrency tests.
/// Tạo schema qua EnsureCreated (đã có migration nhưng test dùng DB riêng
/// TICKETING_TEST_DB hoặc ticketing_test) và seed dữ liệu Inventory.
/// </summary>
public sealed class InventoryTestFixture : IAsyncLifetime
{
    public const string ShowId = "8f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a10";
    public const string TtVipId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a20";

    public string ConnectionString { get; private set; } =
        (Environment.GetEnvironmentVariable("TICKETING_INV_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_inv_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=50;Connection Idle Lifetime=60";

    private bool _schemaInitialized;

    public async Task InitializeAsync() => await ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Xoá dữ liệu, tạo schema một lần, rồi seed dữ liệu sạch.</summary>
    public async Task ResetAsync()
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        await using var db = new InventoryDbContext(options);
        if (!_schemaInitialized)
        {
            await EnsureDatabaseExistsAsync();
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
            _schemaInitialized = true;
        }
        else
        {
            await PostgresTestDatabase.TruncateAsync(db);
        }

        // Seed: 10 inventory units cho show, 1 bucket VIP capacity=100
        var showId = Guid.Parse(ShowId);
        var ttVip = Guid.Parse(TtVipId);

        var units = Enumerable.Range(1, 10).Select(i => new InventoryUnit
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            TicketTypeId = ttVip,
            SeatDefinitionId = Guid.NewGuid(),
            RowLabel = "A",
            SeatNumber = i.ToString(),
            Status = InventoryUnitStatus.Available,
            Version = 0
        }).ToList();

        db.InventoryUnits.AddRange(units);
        db.InventoryBuckets.Add(new InventoryBucket
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            TicketTypeId = ttVip,
            SellableCapacity = 100,
            SoldQuantity = 0,
            HeldQuantity = 0
        });

        await db.SaveChangesAsync();
    }

    /// <summary>Đảm bảo database test tồn tại (tạo nếu chưa có) qua connection master.</summary>
    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var dbName = builder.Database ?? "ticketing_test";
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

    public async Task<Guid> GetFirstAvailableUnitIdAsync()
    {
        await using var db = CreateDb();
        return await db.InventoryUnits
            .Where(u => u.Status == InventoryUnitStatus.Available)
            .Select(u => u.Id)
            .FirstAsync();
    }

    public async Task<List<Guid>> GetAvailableUnitIdsAsync(int count)
    {
        await using var db = CreateDb();
        return await db.InventoryUnits
            .Where(u => u.Status == InventoryUnitStatus.Available)
            .Take(count)
            .Select(u => u.Id)
            .ToListAsync();
    }

    public async Task<Guid> GetBucketIdAsync()
    {
        await using var db = CreateDb();
        return await db.InventoryBuckets.Select(b => b.Id).FirstAsync();
    }

    public InventoryDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ConnectionString)
            .Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new TestConfiguration(ConnectionString));
}
