using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using BookingConcurrencySpike.Data;
using BookingConcurrencySpike.Models;
using Npgsql;

namespace BookingConcurrencySpike.Domain;

/// <summary>
/// Core hold service implementing:
/// 1. Reserved-seat hold: all-or-nothing, conditional UPDATE, deterministic lock order
/// 2. GA capacity hold: locked bucket counter with CHECK constraint
/// Both paths check and write idempotency records within the same transaction.
/// </summary>
public class HoldService(SpikeDb db, ILogger<HoldService> logger)
{
    private static readonly TimeSpan HoldTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);
    private const int MaxRetryAttempts = 3;

    // -------------------------------------------------------------------------
    // Reserved seat hold
    // -------------------------------------------------------------------------

    public async Task<HoldResult> CreateReservedHoldAsync(
        CreateReservedHoldRequest request,
        CancellationToken ct = default)
    {
        return await ExecuteWithBoundedRetryAsync(
            () => CreateReservedHoldOnceAsync(request, ct),
            "reserved",
            request.ActorId,
            ct);
    }

    private async Task<HoldResult> CreateReservedHoldOnceAsync(
        CreateReservedHoldRequest request,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();

        if (request.InventoryUnitIds.Length == 0)
            return Fail(HoldResultStatus.Error, "No inventory units specified", sw);

        var keyHash = ComputeHash(request.IdempotencyKey);
        var scope = "holds:reserved";

        try
        {
            await using var conn = (Npgsql.NpgsqlConnection)await db.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted, ct);

            // 1. Check / insert idempotency record
            var existing = await SpikeDb.GetIdempotencyRecordAsync(conn, tx, scope, request.ActorId, keyHash);

            if (existing is not null)
            {
                if (existing.request_fingerprint != request.RequestFingerprint)
                    return Fail(HoldResultStatus.IdempotencyConflict,
                        "Idempotency key reused with different request", sw);

                if (existing.status == "COMPLETED" && existing.resource_id.HasValue)
                {
                    await tx.CommitAsync(ct);
                    return new HoldResult(HoldResultStatus.IdempotentReplay,
                        existing.resource_id.Value, LatencyMs: sw.ElapsedMilliseconds);
                }

                // PROCESSING — treat as in-flight; caller should retry after a moment
                await tx.CommitAsync(ct);
                return Fail(HoldResultStatus.Error, "Request still processing; retry shortly", sw);
            }

            // Insert new idempotency record (status=PROCESSING)
            var dbNow = await SpikeDb.GetDbNowAsync(conn, tx);
            await SpikeDb.InsertIdempotencyRecordAsync(conn, tx, scope, request.ActorId,
                keyHash, request.RequestFingerprint, dbNow.Add(IdempotencyRetention));

            // 2. Conditional UPDATE all seats in one statement with a temporary hold ID or create hold first
            var expiresAt = dbNow.Add(HoldTtl);
            var holdId = Guid.NewGuid();

            var updated = await SpikeDb.ConditionalUpdateUnitsToHeldAsync(
                conn, tx, request.InventoryUnitIds, holdId, expiresAt, dbNow);

            // 3. All-or-nothing: rollback if any seat was unavailable
            if (updated != request.InventoryUnitIds.Length)
            {
                await tx.RollbackAsync(ct);
                logger.LogInformation(
                    "Reserved hold failed: requested {Requested}, available {Available}",
                    request.InventoryUnitIds.Length, updated);
                return Fail(HoldResultStatus.InventoryUnavailable,
                    $"Only {updated}/{request.InventoryUnitIds.Length} seats available", sw);
            }

            // Insert hold record with the pre-generated holdId
            const string insertHoldWithIdSql = """
                INSERT INTO holds (id, show_id, actor_id, hold_type, status, expires_at, idempotency_key)
                VALUES (@HoldId, @ShowId, @ActorId, 'RESERVED', 'ACTIVE', @ExpiresAt, @IdempotencyKey)
                """;
            await conn.ExecuteAsync(insertHoldWithIdSql,
                new { HoldId = holdId, ShowId = request.ShowId, ActorId = request.ActorId, ExpiresAt = expiresAt, IdempotencyKey = request.IdempotencyKey }, tx);

            // 4. Insert hold items
            await SpikeDb.InsertHoldItemsForUnitsAsync(conn, tx, holdId, request.InventoryUnitIds);

            // 5. Complete idempotency record
            await SpikeDb.CompleteIdempotencyRecordAsync(conn, tx, scope, request.ActorId, keyHash, holdId, 201);

            await tx.CommitAsync(ct);
            sw.Stop();

            logger.LogInformation("Reserved hold {HoldId} created for actor {ActorId} in {Ms}ms",
                holdId, request.ActorId, sw.ElapsedMilliseconds);

            return new HoldResult(HoldResultStatus.Created, holdId, LatencyMs: sw.ElapsedMilliseconds);
        }
        catch (PostgresException pgEx) when (pgEx.SqlState == "40001" || pgEx.SqlState == "40P01")
        {
            // Serialization failure or deadlock — caller should retry
            logger.LogWarning("Deadlock on reserved hold for actor {ActorId}: {Msg}", request.ActorId, pgEx.Message);
            return Fail(HoldResultStatus.Deadlock, "Deadlock detected; please retry", sw);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error creating reserved hold for actor {ActorId}", request.ActorId);
            return Fail(HoldResultStatus.Error, ex.Message, sw);
        }
    }

    // -------------------------------------------------------------------------
    // General admission hold
    // -------------------------------------------------------------------------

    public async Task<HoldResult> CreateGaHoldAsync(
        CreateGaHoldRequest request,
        CancellationToken ct = default)
    {
        return await ExecuteWithBoundedRetryAsync(
            () => CreateGaHoldOnceAsync(request, ct),
            "ga",
            request.ActorId,
            ct);
    }

    private async Task<HoldResult> CreateGaHoldOnceAsync(
        CreateGaHoldRequest request,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (request.Quantity <= 0)
            return Fail(HoldResultStatus.Error, "Quantity must be positive", sw);

        var keyHash = ComputeHash(request.IdempotencyKey);
        var scope = "holds:ga";

        try
        {
            await using var conn = (Npgsql.NpgsqlConnection)await db.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted, ct);

            // Idempotency check
            var existing = await SpikeDb.GetIdempotencyRecordAsync(conn, tx, scope, request.ActorId, keyHash);
            if (existing is not null)
            {
                if (existing.request_fingerprint != request.RequestFingerprint)
                    return Fail(HoldResultStatus.IdempotencyConflict, "Idempotency key reused with different request", sw);
                if (existing.status == "COMPLETED" && existing.resource_id.HasValue)
                {
                    await tx.CommitAsync(ct);
                    return new HoldResult(HoldResultStatus.IdempotentReplay, existing.resource_id.Value, LatencyMs: sw.ElapsedMilliseconds);
                }
                await tx.CommitAsync(ct);
                return Fail(HoldResultStatus.Error, "Request still processing; retry shortly", sw);
            }

            var dbNow = await SpikeDb.GetDbNowAsync(conn, tx);
            await SpikeDb.InsertIdempotencyRecordAsync(conn, tx, scope, request.ActorId,
                keyHash, request.RequestFingerprint, dbNow.Add(IdempotencyRetention));

            // Lock bucket row exclusively
            var bucket = await SpikeDb.LockBucketAsync(conn, tx, request.BucketId);
            if (bucket is null)
            {
                await tx.RollbackAsync(ct);
                return Fail(HoldResultStatus.Error, "Bucket not found", sw);
            }

            int available = bucket.sellable_capacity - bucket.sold_quantity - bucket.held_quantity;
            if (request.Quantity > available)
            {
                await tx.RollbackAsync(ct);
                return Fail(HoldResultStatus.InventoryUnavailable,
                    $"Only {available} spots available, requested {request.Quantity}", sw);
            }

            // Try increment — double-protected by CHECK constraint in DB
            var affected = await SpikeDb.IncrementBucketHeldAsync(conn, tx, request.BucketId, request.Quantity);
            if (affected != 1)
            {
                await tx.RollbackAsync(ct);
                return Fail(HoldResultStatus.InventoryUnavailable, "Capacity check failed at DB level", sw);
            }

            var expiresAt = dbNow.Add(HoldTtl);
            var holdId = await SpikeDb.InsertHoldAsync(conn, tx,
                request.ShowId, request.ActorId, "GA", expiresAt, request.IdempotencyKey);
            await SpikeDb.InsertHoldItemForBucketAsync(conn, tx, holdId, request.BucketId, request.Quantity);
            await SpikeDb.CompleteIdempotencyRecordAsync(conn, tx, scope, request.ActorId, keyHash, holdId, 201);

            await tx.CommitAsync(ct);
            sw.Stop();

            logger.LogInformation("GA hold {HoldId} created for actor {ActorId} qty={Qty} in {Ms}ms",
                holdId, request.ActorId, request.Quantity, sw.ElapsedMilliseconds);

            return new HoldResult(HoldResultStatus.Created, holdId, LatencyMs: sw.ElapsedMilliseconds);
        }
        catch (PostgresException pgEx) when (pgEx.SqlState == "40001" || pgEx.SqlState == "40P01")
        {
            logger.LogWarning("Deadlock on GA hold for actor {ActorId}", request.ActorId);
            return Fail(HoldResultStatus.Deadlock, "Deadlock; please retry", sw);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error creating GA hold for actor {ActorId}", request.ActorId);
            return Fail(HoldResultStatus.Error, ex.Message, sw);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static HoldResult Fail(HoldResultStatus status, string message, Stopwatch sw)
    {
        sw.Stop();
        return new HoldResult(status, ErrorMessage: message, LatencyMs: sw.ElapsedMilliseconds);
    }

    private async Task<HoldResult> ExecuteWithBoundedRetryAsync(
        Func<Task<HoldResult>> operation,
        string operationName,
        string actorId,
        CancellationToken ct)
    {
        HoldResult? lastResult = null;

        for (var attempt = 1; attempt <= MaxRetryAttempts; attempt++)
        {
            lastResult = await operation();
            if (lastResult.Status != HoldResultStatus.Deadlock)
            {
                return lastResult;
            }

            if (attempt == MaxRetryAttempts)
            {
                break;
            }

            var delayMs = 25 * attempt + Random.Shared.Next(0, 25);
            logger.LogWarning(
                "Retrying {OperationName} hold after retryable database conflict. Actor={ActorId} Attempt={Attempt}/{MaxAttempts} DelayMs={DelayMs}",
                operationName,
                actorId,
                attempt,
                MaxRetryAttempts,
                delayMs);

            await Task.Delay(delayMs, ct);
        }

        return lastResult ?? new HoldResult(
            HoldResultStatus.Error,
            ErrorMessage: $"No result returned after {MaxRetryAttempts} attempts");
    }
}
