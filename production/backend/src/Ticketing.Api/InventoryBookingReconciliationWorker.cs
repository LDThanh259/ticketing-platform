using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Ticketing.Api;

internal sealed class InventoryBookingReconciliationWorker(
    IConfiguration configuration,
    ILogger<InventoryBookingReconciliationWorker> logger) : BackgroundService
{
    private const string ReconciliationSql = """
        SELECT 'ga_bucket_counter' AS kind, COUNT(*)::bigint AS mismatches
        FROM (
            SELECT b."Id"
            FROM "inventory_buckets" b
            LEFT JOIN "inventory_bucket_holds" h ON h."BucketId" = b."Id" AND h."Released" = FALSE
            GROUP BY b."Id", b."HeldQuantity"
            HAVING b."HeldQuantity" - COALESCE(SUM(h."Quantity") FILTER (
                       WHERE h."CreatedAt" > NOW() - INTERVAL '2 minutes'), 0)
                   <> COALESCE(SUM(h."Quantity") FILTER (
                       WHERE h."CreatedAt" <= NOW() - INTERVAL '2 minutes'), 0)
        ) q
        UNION ALL
        SELECT 'ga_bucket_capacity', COUNT(*)::bigint
        FROM "inventory_buckets"
        WHERE "HeldQuantity" < 0 OR "SoldQuantity" < 0 OR "SellableCapacity" < 0
           OR "HeldQuantity" + "SoldQuantity" > "SellableCapacity"
        UNION ALL
        SELECT 'stale_seat_hold', COUNT(*)::bigint
        FROM "inventory_units"
        WHERE "Status" = 'Held'
          AND ("ActiveHoldId" IS NULL OR "HoldExpiresAt" IS NULL OR "HoldExpiresAt" < NOW() - INTERVAL '2 minutes')
        UNION ALL
        SELECT 'held_seat_without_booking_hold', COUNT(*)::bigint
        FROM "inventory_units" u
        LEFT JOIN "holds" h ON h."Id" = u."ActiveHoldId"
        LEFT JOIN "hold_items" hi ON hi."HoldId" = h."Id" AND hi."InventoryUnitId" = u."Id"
        WHERE u."Status" = 'Held'
          AND u."HoldExpiresAt" < NOW() - INTERVAL '2 minutes'
          AND (hi."Id" IS NULL OR NOT (
              (h."Status" = 'Active' AND h."ExpiresAt" > NOW() AND h."CreatedAt" <= NOW() - INTERVAL '2 minutes')
              OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
                  AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
                  AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes')))
        UNION ALL
        SELECT 'sold_seat_missing_ticket', COUNT(*)::bigint
        FROM "inventory_units" u
        LEFT JOIN "tickets" t ON t."ShowId" = u."ShowId" AND t."InventoryUnitId" = u."Id"
        WHERE u."Status" = 'Sold'
          AND (u."SoldAt" IS NULL OR u."SoldAt" < NOW() - INTERVAL '5 minutes')
          AND t."Id" IS NULL
        UNION ALL
        SELECT 'ticket_without_sold_seat', COUNT(*)::bigint
        FROM "tickets" t
        LEFT JOIN "inventory_units" u ON u."ShowId" = t."ShowId" AND u."Id" = t."InventoryUnitId"
        WHERE t."InventoryUnitId" IS NOT NULL AND t."CreatedAt" <= NOW() - INTERVAL '2 minutes'
          AND (u."Id" IS NULL OR u."Status" <> 'Sold')
        UNION ALL
        SELECT 'active_hold_seat_mismatch', COUNT(*)::bigint
        FROM "holds" h
        JOIN "hold_items" hi ON hi."HoldId" = h."Id"
        LEFT JOIN "inventory_units" u ON u."Id" = hi."InventoryUnitId"
        WHERE h."CreatedAt" <= NOW() - INTERVAL '2 minutes'
          AND ((h."Status" = 'Active' AND h."ExpiresAt" > NOW())
            OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
                AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
                AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes'))
          AND hi."InventoryUnitId" IS NOT NULL
          AND (u."Id" IS NULL OR u."Status" <> 'Held' OR u."ActiveHoldId" IS DISTINCT FROM h."Id")
        UNION ALL
        SELECT 'active_hold_bucket_mismatch', COUNT(*)::bigint
        FROM "holds" h
        JOIN "hold_items" hi ON hi."HoldId" = h."Id" AND hi."BucketId" IS NOT NULL
        LEFT JOIN LATERAL (
            SELECT COALESCE(SUM(bh."Quantity"), 0)::bigint AS quantity
            FROM "inventory_bucket_holds" bh
            WHERE bh."HoldId" = h."Id" AND bh."BucketId" = hi."BucketId" AND bh."Released" = FALSE
        ) allocated ON TRUE
        WHERE h."CreatedAt" <= NOW() - INTERVAL '2 minutes'
          AND ((h."Status" = 'Active' AND h."ExpiresAt" > NOW())
            OR EXISTS (SELECT 1 FROM "orders" o WHERE o."HoldId" = h."Id"
                AND o."Status" = 'PendingPayment' AND o."ExpiresAt" > NOW()
                AND o."CreatedAt" <= NOW() - INTERVAL '2 minutes'))
          AND allocated.quantity <> hi."Quantity"
        UNION ALL
        SELECT 'expired_ga_hold', COUNT(*)::bigint
        FROM "inventory_bucket_holds"
        WHERE "Released" = FALSE AND "ExpiresAt" < NOW() - INTERVAL '2 minutes';
        """;

    private readonly string? _connectionString = configuration.GetConnectionString("Postgres");
    private const int AdvisoryLockClass = 72613;
    private const int AdvisoryLockKey = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString)) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReconcileAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                InventoryReconciliationMetrics.RecordFailure();
                logger.LogError(ex, "Inventory/Booking reconciliation failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        var unpooledConnectionString = new NpgsqlConnectionStringBuilder(_connectionString) { Pooling = false }.ConnectionString;
        await using var connection = new NpgsqlConnection(unpooledConnectionString);
        await connection.OpenAsync(ct);
        await using (var advisoryLock = new NpgsqlCommand(
            "SELECT pg_try_advisory_lock(@class_id, @key_id)", connection))
        {
            advisoryLock.Parameters.AddWithValue("class_id", AdvisoryLockClass);
            advisoryLock.Parameters.AddWithValue("key_id", AdvisoryLockKey);
            if (await advisoryLock.ExecuteScalarAsync(ct) is not true) return;
        }

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            await readOnly.ExecuteNonQueryAsync(ct);
        await using (var timeout = new NpgsqlCommand("SET LOCAL statement_timeout = '15s'", connection, transaction))
            await timeout.ExecuteNonQueryAsync(ct);

        var observed = new Dictionary<string, long>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(ReconciliationSql, connection, transaction) { CommandTimeout = 20 })
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                var kind = reader.GetString(0);
                var count = reader.GetInt64(1);
                observed[kind] = count;
            }
        }

        await using (var activeHolds = new NpgsqlCommand("""
            SELECT COUNT(*) FROM "holds" WHERE "Status" = 'Active' AND "ExpiresAt" > NOW()
            """, connection, transaction))
            InventoryReconciliationMetrics.SetActiveHolds(Convert.ToInt64(await activeHolds.ExecuteScalarAsync(ct)));

        await transaction.CommitAsync(ct);
        foreach (var (kind, count) in InventoryReconciliationMetrics.SetMismatchCycle(observed))
            logger.LogWarning("Inventory/Booking invariant mismatch persisted across two scans {Kind}: {Count} row(s).", kind, count);
        InventoryReconciliationMetrics.MarkCompleted();
    }
}

internal static class InventoryReconciliationMetrics
{
    private static readonly Meter Meter = new("Ticketing.Inventory");
    private static readonly ConcurrentDictionary<string, long> Mismatches = new();
    private static readonly object MismatchGate = new();
    private static Dictionary<string, long> _previousMismatches = new(StringComparer.Ordinal);
    private static long _lastRunTimestamp;
    private static long _failures;
    private static long _activeHolds;

    static InventoryReconciliationMetrics()
    {
        Meter.CreateObservableGauge("inventory_reconciliation_mismatches", ObserveMismatches,
            unit: "rows", description: "Rows violating cross-module inventory invariants");
        Meter.CreateObservableGauge("inventory_reconciliation_last_run_timestamp_seconds",
            () => Interlocked.Read(ref _lastRunTimestamp), unit: "s");
        Meter.CreateObservableGauge("inventory_active_booking_holds",
            () => Interlocked.Read(ref _activeHolds), unit: "holds");
        Meter.CreateObservableGauge("inventory_reconciliation_failures_total",
            () => Interlocked.Read(ref _failures), unit: "runs");
    }

    public static IReadOnlyDictionary<string, long> SetMismatchCycle(IReadOnlyDictionary<string, long> observed)
    {
        lock (MismatchGate)
        {
            var current = observed.Where(row => row.Value > 0)
                .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
            foreach (var previousKind in _previousMismatches.Keys)
            {
                if (current.TryGetValue(previousKind, out var count))
                    Mismatches[previousKind] = count;
                else
                    Mismatches.TryRemove(previousKind, out _);
            }

            foreach (var kind in Mismatches.Keys)
                if (!current.ContainsKey(kind)) Mismatches.TryRemove(kind, out _);

            _previousMismatches = current;
            return current.Where(row => Mismatches.ContainsKey(row.Key))
                .ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
        }
    }
    public static void SetActiveHolds(long count) => Interlocked.Exchange(ref _activeHolds, count);
    public static void MarkCompleted() => Interlocked.Exchange(ref _lastRunTimestamp,
        DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public static void RecordFailure() => Interlocked.Increment(ref _failures);

    private static IEnumerable<Measurement<long>> ObserveMismatches()
    {
        foreach (var (kind, count) in Mismatches)
            yield return new Measurement<long>(count, new KeyValuePair<string, object?>("kind", kind));
    }
}
