using Dapper;
using Npgsql;
using Xunit;

namespace BookingConcurrencySpike.Tests;

/// <summary>
/// Shared test database fixture.
/// Connects to the spike PostgreSQL container (port 5433).
/// Each test class resets state by truncating tables between runs.
/// </summary>
public class TestDatabaseFixture : IAsyncLifetime
{
    public const string ConnectionString =
        "Host=localhost;Port=5433;Database=ticketing_spike;Username=spike_user;Password=spike_password_dev_only;Pooling=true;Maximum Pool Size=50";

    // Fixed test data (from V002 seed)
    public static readonly Guid ShowId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid TtStandard = Guid.Parse("00000000-0000-0000-0001-000000000001");
    public static readonly Guid TtVip = Guid.Parse("00000000-0000-0000-0001-000000000002");
    public static readonly Guid TtStanding = Guid.Parse("00000000-0000-0000-0001-000000000003");

    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        DataSource = new NpgsqlDataSourceBuilder(ConnectionString).Build();

        // Verify connection
        await using var conn = await DataSource.OpenConnectionAsync();
        var version = await conn.ExecuteScalarAsync<string>("SELECT version()");
        Console.WriteLine($"[TestDb] Connected: {version}");
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
    }

    /// <summary>Reset spike tables to seed state between test runs.</summary>
    public async Task ResetAsync()
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync("""
            TRUNCATE TABLE payment_events, hold_items, holds, idempotency_records, orders RESTART IDENTITY CASCADE;
            UPDATE inventory_units SET status='AVAILABLE', active_hold_id=NULL, hold_expires_at=NULL, sold_at=NULL, version=0;
            UPDATE inventory_buckets SET sold_quantity=0, held_quantity=0;
            """);
    }

    public async Task<Guid> GetFirstAvailableUnitIdAsync()
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<Guid>(
            "SELECT id FROM inventory_units WHERE show_id=@ShowId AND status='AVAILABLE' ORDER BY label LIMIT 1",
            new { ShowId });
    }

    public async Task<Guid[]> GetAvailableUnitIdsAsync(int count)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        var ids = await conn.QueryAsync<Guid>(
            "SELECT id FROM inventory_units WHERE show_id=@ShowId AND status='AVAILABLE' ORDER BY label LIMIT @Count",
            new { ShowId, Count = count });
        return ids.ToArray();
    }

    public async Task<Guid> GetBucketIdAsync(Guid ticketTypeId)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<Guid>(
            "SELECT id FROM inventory_buckets WHERE show_id=@ShowId AND ticket_type_id=@TtId",
            new { ShowId, TtId = ticketTypeId });
    }

    // ---- Invariant queries ----

    public async Task<int> CountActiveHoldsForUnitAsync(Guid unitId)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM hold_items hi
            JOIN holds h ON h.id = hi.hold_id
            WHERE hi.inventory_unit_id = @UnitId
              AND h.status = 'ACTIVE'
              AND h.expires_at > NOW()
            """, new { UnitId = unitId });
    }

    public async Task<bool> IsBucketOverbookedAsync(Guid bucketId)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<bool>("""
            SELECT held_quantity + sold_quantity > sellable_capacity
            FROM inventory_buckets WHERE id = @BucketId
            """, new { BucketId = bucketId });
    }

    public async Task<(int Held, int Sold, int Capacity)> GetBucketCountsAsync(Guid bucketId)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.QuerySingleAsync<(int, int, int)>(
            "SELECT held_quantity, sold_quantity, sellable_capacity FROM inventory_buckets WHERE id=@BucketId",
            new { BucketId = bucketId });
    }

    public async Task<string?> GetOrderStatusAsync(Guid orderId)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<string?>(
            "SELECT status FROM orders WHERE id=@OrderId", new { OrderId = orderId });
    }

    public async Task<Guid> CreateTestOrderAsync(Guid? holdId, long amountMinor, int expirySeconds = 3600)
    {
        await using var conn = await DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<Guid>("""
            INSERT INTO orders (hold_id, actor_id, status, amount_minor, currency, expires_at)
            VALUES (@HoldId, 'test-actor', 'PENDING_PAYMENT', @Amount, 'VND', NOW() + (@ExpirySeconds || ' seconds')::INTERVAL)
            RETURNING id
            """, new { HoldId = holdId, Amount = amountMinor, ExpirySeconds = expirySeconds });
    }
}
