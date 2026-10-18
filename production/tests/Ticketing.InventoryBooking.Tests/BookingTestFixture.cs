using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fixture cho CreateHoldHandler tests — tạo cả schema Inventory + Booking trên test DB.
/// </summary>
public sealed class BookingTestFixture : IAsyncLifetime
{
    public const string ShowId = "5f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a30";
    public const string TtSeatId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a21";
    public const string TtGaId = "3f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a22";

    public string ConnectionString { get; private set; } =
        (Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_test;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=50;Connection Idle Lifetime=60";

    private bool _schemaInitialized;

    public async Task InitializeAsync() => await ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetAsync()
    {
        // Dùng UNPOOLED connection cho DDL — tránh cạn pool
        var ddlCs = ConnectionString + ";Pooling=false";
        var invOptions = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ddlCs).Options;
        var bkOptions = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(ddlCs).Options;

        if (!_schemaInitialized)
        {
            await EnsureDatabaseExistsAsync();

            // Create the real schema once; per-test resets only clear data below.
            await using (var inv = new InventoryDbContext(invOptions))
                await inv.Database.EnsureDeletedAsync();
            await using (var inv = new InventoryDbContext(invOptions))
                await inv.Database.MigrateAsync();
            await using (var bk = new BookingDbContext(bkOptions))
                await bk.Database.MigrateAsync();
            _schemaInitialized = true;
        }
        else
        {
            await using (var inv = new InventoryDbContext(invOptions))
                await PostgresTestDatabase.TruncateAsync(inv);
            await using (var bk = new BookingDbContext(bkOptions))
                await PostgresTestDatabase.TruncateAsync(bk);
        }

        // Seed Inventory
        var showId = Guid.Parse(ShowId);
        await using (var inv = new InventoryDbContext(invOptions))
        {
            inv.InventoryUnits.AddRange(Enumerable.Range(1, 10).Select(i => new InventoryUnit
            {
                Id = Guid.NewGuid(),
                ShowId = showId,
                TicketTypeId = Guid.Parse(TtSeatId),
                SeatDefinitionId = Guid.NewGuid(),
                RowLabel = "B",
                SeatNumber = i.ToString(),
                Status = InventoryUnitStatus.Available,
                Version = 0
            }));
            inv.InventoryBuckets.Add(new InventoryBucket
            {
                Id = Guid.NewGuid(),
                ShowId = showId,
                TicketTypeId = Guid.Parse(TtGaId),
                SellableCapacity = 100,
                SoldQuantity = 0,
                HeldQuantity = 0
            });
            await inv.SaveChangesAsync();
        }

        await using (var booking = new BookingDbContext(bkOptions))
        {
            if (!await booking.FeePolicies.AnyAsync(policy => policy.Id == LegacyZeroOrderSnapshot.FeePolicyId))
            {
                booking.FeePolicies.Add(new FeePolicy
                {
                    Id = LegacyZeroOrderSnapshot.FeePolicyId,
                    Version = 0,
                    Status = FeePolicyStatus.Retired,
                    EffectiveFrom = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
                    FeeType = PlatformFeeType.FixedPerOrder,
                    FixedPerOrderMinor = 0,
                    VatEnabled = false,
                    RoundingMode = FeeRoundingMode.HalfUp,
                    CurrencyCodesJson = "[]",
                    FeeBearer = FeeBearer.Organizer,
                    CreatedAt = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
                    ChangeNote = "legacy-zero: historical test orders"
                });
                await booking.SaveChangesAsync();
            }
        }
    }

    public async Task<(Guid unitId1, Guid unitId2, Guid bucketId)> GetSeedIdsAsync()
    {
        await using var inv = CreateInventoryDb();
        var units = await inv.InventoryUnits
            .Where(u => u.ShowId == Guid.Parse(ShowId))
            .OrderBy(u => u.SeatNumber)
            .Select(u => u.Id)
            .Take(2)
            .ToListAsync();
        var bucketId = await inv.InventoryBuckets
            .Where(b => b.ShowId == Guid.Parse(ShowId))
            .Select(b => b.Id)
            .FirstAsync();
        return (units[0], units[1], bucketId);
    }

    public InventoryDbContext CreateInventoryDb() =>
        new(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ConnectionString).Options);

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(ConnectionString).Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new TestConfiguration(ConnectionString));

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
}

/// <summary>Configuration stub — cung cấp connection string "Postgres" cho CrossModuleUnitOfWork.</summary>
public sealed class TestConfiguration : IConfiguration
{
    private readonly Dictionary<string, string?> _data;

    public TestConfiguration(string connectionString)
    {
        _data = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = connectionString
        };
    }

    public string? this[string key]
    {
        get => _data.TryGetValue(key, out var v) ? v : null;
        set => _data[key] = value;
    }

    public IEnumerable<IConfigurationSection> GetChildren() => [];
    public IChangeToken GetReloadToken() => new StubChangeToken();
    public IConfigurationSection GetSection(string key) =>
        new StubConfigurationSection(key, this);
    public void Reload() { }

    private sealed class StubConfigurationSection(string key, TestConfiguration root) : IConfigurationSection
    {
        public string? this[string childKey]
        {
            get => root[$"{key}:{childKey}"];
            set { }
        }
        public string Key => key;
        public string Path => key;
        public string? Value
        {
            get => root[key];
            set { }
        }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new StubChangeToken();
        public IConfigurationSection GetSection(string childKey) =>
            new StubConfigurationSection($"{key}:{childKey}", root);
        public void Reload() { }
    }

    private sealed class StubChangeToken : IChangeToken
    {
        public bool HasChanged => false;
        public bool ActiveChangeCallbacks => false;
        public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) =>
            new NoopDisposable();
        private sealed class NoopDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }
}
