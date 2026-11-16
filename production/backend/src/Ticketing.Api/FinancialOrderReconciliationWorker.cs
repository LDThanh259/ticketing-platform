using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics.Metrics;
using Npgsql;

namespace Ticketing.Api;

/// <summary>Read-only cross-module checks for order and payment consistency.</summary>
internal sealed class FinancialOrderReconciliationWorker(
    IConfiguration configuration,
    ILogger<FinancialOrderReconciliationWorker> logger) : BackgroundService
{
    private const int AdvisoryLockClass = 72614;
    private const int AdvisoryLockKey = 1;
    private const string ReconciliationSql = """
        WITH anomalies AS (
            SELECT 'paid_order_without_paid_attempt' AS kind, o."Id"
            FROM "orders" o
            WHERE o."Status" = 'Paid'
              AND NOT EXISTS (SELECT 1 FROM "payment_attempts" a WHERE a."OrderId" = o."Id" AND a."Status" = 'Paid')
            UNION ALL
            SELECT 'order_item_total_mismatch', o."Id"
            FROM "orders" o
            LEFT JOIN "order_items" i ON i."OrderId" = o."Id"
            GROUP BY o."Id", o."TicketSubtotalMinor"
            HAVING o."TicketSubtotalMinor"::numeric <> COALESCE(SUM(i."UnitPriceMinor"::numeric * i."Quantity"::numeric), 0)
            UNION ALL
            SELECT 'order_buyer_total_mismatch', o."Id"
            FROM "orders" o
            WHERE o."AmountMinor" <> o."TicketSubtotalMinor"
               OR o."FeeBearer" <> 'Organizer'
               OR o."BuyerTotalMinor" <> o."TicketSubtotalMinor"
            UNION ALL
            SELECT 'paid_attempt_with_unsettled_order', a."Id"
            FROM "payment_attempts" a
            JOIN "orders" o ON o."Id" = a."OrderId"
            WHERE a."Status" = 'Paid'
              AND o."Status" NOT IN ('Paid','RefundPending','Refunded','LateSuccessRefundPending')
            UNION ALL
            SELECT 'refunded_order_without_refund_confirmation', o."Id"
            FROM "orders" o
            WHERE o."Status" = 'Refunded'
              AND NOT EXISTS (SELECT 1 FROM "payment_attempts" a WHERE a."OrderId" = o."Id" AND a."Status" = 'Refunded')
            UNION ALL
            SELECT 'published_ticket_type_without_inventory', tt."Id"
            FROM "ticket_types" tt
            JOIN "shows" s ON s."Id" = tt."ShowId"
            JOIN "events" e ON e."Id" = s."EventId"
            WHERE e."Status" = 'Published'
              AND e."ApprovedAt" <= NOW() - make_interval(mins => @readiness_grace_minutes)
              AND s."Status" NOT IN ('Cancelled','Completed')
              AND tt."Status" <> 'Closed'
              AND NOT EXISTS (SELECT 1 FROM "inventory_buckets" b WHERE b."TicketTypeId" = tt."Id")
              AND NOT EXISTS (SELECT 1 FROM "inventory_units" u WHERE u."TicketTypeId" = tt."Id")
        )
        SELECT kind, COUNT(*)::bigint
        FROM anomalies
        GROUP BY kind;
        """;

    private readonly string? _connectionString = configuration.GetConnectionString("Postgres");
    private readonly int _intervalSeconds = Math.Clamp(configuration.GetValue("Booking:FinancialReconciliationIntervalSeconds", 60), 10, 3600);
    private readonly int _readinessGraceMinutes = Math.Clamp(configuration.GetValue("Catalog:InventoryReadinessGraceMinutes", 10), 1, 1440);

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
                FinancialOrderReconciliationMetrics.RecordFailure();
                logger.LogError(ex, "Financial order reconciliation failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), stoppingToken);
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_connectionString) { Pooling = false }.ConnectionString;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using (var advisoryLock = new NpgsqlCommand("SELECT pg_try_advisory_lock(@class_id, @key_id)", connection))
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

        var anomalies = new Dictionary<string, long>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(ReconciliationSql, connection, transaction) { CommandTimeout = 20 })
        {
            command.Parameters.AddWithValue("readiness_grace_minutes", _readinessGraceMinutes);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) anomalies[reader.GetString(0)] = reader.GetInt64(1);
        }

        var orderCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("SELECT \"Status\", COUNT(*)::bigint FROM \"orders\" GROUP BY \"Status\"", connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) orderCounts[reader.GetString(0)] = reader.GetInt64(1);

        await using (var command = new NpgsqlCommand("SELECT COUNT(*)::bigint FROM \"orders\" WHERE \"Status\" = 'PendingPayment' AND \"ExpiresAt\" <= NOW()", connection, transaction))
            FinancialOrderReconciliationMetrics.SetOverduePending(Convert.ToInt64(await command.ExecuteScalarAsync(ct)));

        await transaction.CommitAsync(ct);
        FinancialOrderReconciliationMetrics.SetAnomalies(anomalies);
        FinancialOrderReconciliationMetrics.SetOrderCounts(orderCounts);
        FinancialOrderReconciliationMetrics.MarkCompleted();
        foreach (var (kind, count) in anomalies.Where(row => row.Value > 0))
            logger.LogWarning("Financial order invariant {Kind}: {Count} row(s).", kind, count);
    }
}

internal static class FinancialOrderReconciliationMetrics
{
    private static readonly Meter Meter = new("Ticketing.Booking");
    private static readonly ConcurrentDictionary<string, long> Anomalies = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, long> OrderCounts = new(StringComparer.Ordinal);
    private static readonly object Gate = new();
    private static long _overduePending;
    private static long _lastRunTimestamp;
    private static long _failures;

    static FinancialOrderReconciliationMetrics()
    {
        Meter.CreateObservableGauge("booking_reconciliation_anomalies", Observe(Anomalies), unit: "rows");
        Meter.CreateObservableGauge("booking_order_count", Observe(OrderCounts), unit: "orders");
        Meter.CreateObservableGauge("booking_orders_past_expiry", () => Interlocked.Read(ref _overduePending), unit: "orders");
        Meter.CreateObservableGauge("booking_financial_reconciliation_last_run_timestamp_seconds", () => Interlocked.Read(ref _lastRunTimestamp), unit: "s");
        Meter.CreateObservableGauge("booking_financial_reconciliation_failures_total", () => Interlocked.Read(ref _failures), unit: "runs");
    }

    public static void SetAnomalies(IReadOnlyDictionary<string, long> values) => Replace(Anomalies, values);
    public static void SetOrderCounts(IReadOnlyDictionary<string, long> values) => Replace(OrderCounts, values);
    public static void SetOverduePending(long count) => Interlocked.Exchange(ref _overduePending, count);
    public static void MarkCompleted() => Interlocked.Exchange(ref _lastRunTimestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public static void RecordFailure() => Interlocked.Increment(ref _failures);

    private static void Replace(ConcurrentDictionary<string, long> target, IReadOnlyDictionary<string, long> values)
    {
        lock (Gate)
        {
            target.Clear();
            foreach (var (key, value) in values.Where(row => row.Value > 0)) target[key] = value;
        }
    }

    private static Func<IEnumerable<Measurement<long>>> Observe(ConcurrentDictionary<string, long> source) => () =>
        source.Select(row => new Measurement<long>(row.Value, new KeyValuePair<string, object?>("status_or_kind", row.Key))).ToArray();
}
