using System.Data;
using Dapper;
using Npgsql;
using BookingConcurrencySpike.Models;

namespace BookingConcurrencySpike.Data;

/// <summary>
/// Raw SQL data access using Dapper + Npgsql.
/// Spike-only: no abstraction layers, direct SQL for transparency.
/// </summary>
public class SpikeDb(NpgsqlDataSource dataSource)
{
    public async Task<IDbConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = await dataSource.OpenConnectionAsync(ct);
        return conn;
    }

    /// <summary>
    /// Lock inventory_unit rows in deterministic order using SELECT FOR UPDATE.
    /// Returns locked rows that are AVAILABLE or HELD-but-expired.
    /// </summary>
    public static async Task<IEnumerable<InventoryUnit>> LockUnitsAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid showId,
        Guid[] unitIds,
        DateTimeOffset dbNow)
    {
        // Sort IDs to prevent deadlock (consistent lock ordering)
        var sortedIds = unitIds.OrderBy(id => id).ToArray();

        const string sql = """
            SELECT id, show_id, label, section, status, active_hold_id, hold_expires_at, version
            FROM inventory_units
            WHERE show_id = @ShowId
              AND id = ANY(@UnitIds)
            ORDER BY id
            FOR UPDATE
            """;

        return await conn.QueryAsync<InventoryUnit>(sql, new { ShowId = showId, UnitIds = sortedIds }, tx);
    }

    /// <summary>
    /// Conditional UPDATE: mark seats as HELD in one statement.
    /// Returns the number of rows actually updated.
    /// </summary>
    public static async Task<int> ConditionalUpdateUnitsToHeldAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid[] unitIds,
        Guid holdId,
        DateTime expiresAt,
        DateTime dbNow)
    {
        const string sql = """
            UPDATE inventory_units
            SET status          = 'HELD',
                active_hold_id  = @HoldId,
                hold_expires_at = @ExpiresAt,
                version         = version + 1
            WHERE id = ANY(@UnitIds)
              AND (
                  status = 'AVAILABLE'
                  OR (status = 'HELD' AND hold_expires_at <= @DbNow)
              )
            """;

        return await conn.ExecuteAsync(sql,
            new { UnitIds = unitIds, HoldId = holdId, ExpiresAt = expiresAt, DbNow = dbNow }, tx);
    }

    public static async Task<DateTime> GetDbNowAsync(IDbConnection conn, IDbTransaction? tx = null)
    {
        return await conn.ExecuteScalarAsync<DateTime>("SELECT NOW()", transaction: tx);
    }

    public static async Task<Guid> InsertHoldAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid showId,
        string actorId,
        string holdType,
        DateTime expiresAt,
        string? idempotencyKey)
    {
        const string sql = """
            INSERT INTO holds (show_id, actor_id, hold_type, status, expires_at, idempotency_key)
            VALUES (@ShowId, @ActorId, @HoldType, 'ACTIVE', @ExpiresAt, @IdempotencyKey)
            RETURNING id
            """;

        return await conn.ExecuteScalarAsync<Guid>(sql,
            new { ShowId = showId, ActorId = actorId, HoldType = holdType, ExpiresAt = expiresAt, IdempotencyKey = idempotencyKey }, tx);
    }

    public static async Task InsertHoldItemsForUnitsAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid holdId,
        Guid[] unitIds)
    {
        const string sql = """
            INSERT INTO hold_items (hold_id, inventory_unit_id, quantity)
            SELECT @HoldId, unnest(@UnitIds), 1
            """;

        await conn.ExecuteAsync(sql, new { HoldId = holdId, UnitIds = unitIds }, tx);
    }

    public static async Task InsertHoldItemForBucketAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid holdId,
        Guid bucketId,
        int quantity)
    {
        const string sql = """
            INSERT INTO hold_items (hold_id, bucket_id, quantity)
            VALUES (@HoldId, @BucketId, @Quantity)
            """;

        await conn.ExecuteAsync(sql, new { HoldId = holdId, BucketId = bucketId, Quantity = quantity }, tx);
    }

    public static async Task<InventoryBucket?> LockBucketAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid bucketId)
    {
        const string sql = """
            SELECT id, show_id, ticket_type_id, ticket_type_name,
                   sellable_capacity, sold_quantity, held_quantity
            FROM inventory_buckets
            WHERE id = @BucketId
            FOR UPDATE
            """;

        return await conn.QuerySingleOrDefaultAsync<InventoryBucket>(sql, new { BucketId = bucketId }, tx);
    }

    public static async Task<int> IncrementBucketHeldAsync(
        IDbConnection conn,
        IDbTransaction tx,
        Guid bucketId,
        int quantity)
    {
        const string sql = """
            UPDATE inventory_buckets
            SET held_quantity = held_quantity + @Quantity
            WHERE id = @BucketId
              AND held_quantity + sold_quantity + @Quantity <= sellable_capacity
            """;

        return await conn.ExecuteAsync(sql, new { BucketId = bucketId, Quantity = quantity }, tx);
    }

    public static async Task<int> ExpireHeldInventoryBatchAsync(
        IDbConnection conn,
        IDbTransaction tx,
        int batchSize)
    {
        const string sql = """
            WITH expired AS (
                SELECT id
                FROM inventory_units
                WHERE status = 'HELD'
                  AND hold_expires_at <= NOW()
                ORDER BY hold_expires_at, id
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE inventory_units iu
            SET status = 'AVAILABLE',
                active_hold_id = NULL,
                hold_expires_at = NULL,
                version = version + 1
            FROM expired
            WHERE iu.id = expired.id
            """;

        return await conn.ExecuteAsync(sql, new { BatchSize = batchSize }, tx);
    }

    public static async Task<int> ExpireHoldsBatchAsync(
        IDbConnection conn,
        IDbTransaction tx,
        int batchSize)
    {
        const string sql = """
            WITH expired AS (
                SELECT id
                FROM holds
                WHERE status = 'ACTIVE'
                  AND expires_at <= NOW()
                ORDER BY expires_at, id
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE holds h
            SET status = 'EXPIRED'
            FROM expired
            WHERE h.id = expired.id
            """;

        return await conn.ExecuteAsync(sql, new { BatchSize = batchSize }, tx);
    }

    public static async Task<IdempotencyRecord?> GetIdempotencyRecordAsync(
        IDbConnection conn,
        IDbTransaction tx,
        string scope,
        string actorId,
        string keyHash)
    {
        const string sql = """
            SELECT id, scope, actor_id, key_hash, request_fingerprint,
                   status, resource_id, response_status, created_at, expires_at
            FROM idempotency_records
            WHERE scope = @Scope AND actor_id = @ActorId AND key_hash = @KeyHash
            FOR UPDATE
            """;

        return await conn.QuerySingleOrDefaultAsync<IdempotencyRecord>(
            sql, new { Scope = scope, ActorId = actorId, KeyHash = keyHash }, tx);
    }

    public static async Task InsertIdempotencyRecordAsync(
        IDbConnection conn,
        IDbTransaction tx,
        string scope,
        string actorId,
        string keyHash,
        string fingerprint,
        DateTime expiresAt)
    {
        const string sql = """
            INSERT INTO idempotency_records (scope, actor_id, key_hash, request_fingerprint, status, expires_at)
            VALUES (@Scope, @ActorId, @KeyHash, @Fingerprint, 'PROCESSING', @ExpiresAt)
            """;

        await conn.ExecuteAsync(sql,
            new { Scope = scope, ActorId = actorId, KeyHash = keyHash, Fingerprint = fingerprint, ExpiresAt = expiresAt }, tx);
    }

    public static async Task CompleteIdempotencyRecordAsync(
        IDbConnection conn,
        IDbTransaction tx,
        string scope,
        string actorId,
        string keyHash,
        Guid resourceId,
        int responseStatus)
    {
        const string sql = """
            UPDATE idempotency_records
            SET status = 'COMPLETED', resource_id = @ResourceId, response_status = @ResponseStatus
            WHERE scope = @Scope AND actor_id = @ActorId AND key_hash = @KeyHash
            """;

        await conn.ExecuteAsync(sql,
            new { Scope = scope, ActorId = actorId, KeyHash = keyHash, ResourceId = resourceId, ResponseStatus = responseStatus }, tx);
    }
}
