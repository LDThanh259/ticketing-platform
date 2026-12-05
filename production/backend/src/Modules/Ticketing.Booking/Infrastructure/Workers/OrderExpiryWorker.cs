using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Infrastructure.Workers;

/// <summary>Persist expiry for orders whose payment window has elapsed.</summary>
internal sealed class OrderExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<OrderExpiryWorker> logger) : BackgroundService
{
    private const string ExpireBatchSql = """
        WITH expired AS (
            SELECT "Id"
            FROM "orders"
            WHERE "Status" = 'PendingPayment' AND "ExpiresAt" <= NOW()
            ORDER BY "ExpiresAt", "Id"
            FOR UPDATE SKIP LOCKED
            LIMIT @batch_size
        )
        UPDATE "orders" AS o
        SET "Status" = 'Expired'
        FROM expired
        WHERE o."Id" = expired."Id" AND o."Status" = 'PendingPayment'
        """;

    private readonly int _intervalSeconds = Math.Clamp(configuration.GetValue("Booking:OrderExpirySweepIntervalSeconds", 15), 1, 300);
    private readonly int _batchSize = Math.Clamp(configuration.GetValue("Booking:OrderExpirySweepBatchSize", 500), 1, 5000);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var total = await RunCycleAsync(stoppingToken);
                if (total > 0) logger.LogInformation("Marked {OrderCount} expired pending orders.", total);
                OrderExpiryWorkerMetrics.MarkCompleted();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                OrderExpiryWorkerMetrics.RecordFailure();
                logger.LogError(ex, "Order expiry sweep failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), stoppingToken);
        }
    }

    internal async Task<int> RunCycleAsync(CancellationToken ct)
    {
        var total = 0;
        int updated;
        do
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            updated = await db.Database.ExecuteSqlRawAsync(
                ExpireBatchSql,
                [new NpgsqlParameter("batch_size", _batchSize)],
                ct);
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE "order_item_seat_allocations" a
                SET "ReleasedAt" = now()
                FROM "order_items" oi
                JOIN "orders" o ON o."Id" = oi."OrderId"
                WHERE oi."Id" = a."OrderItemId"
                  AND o."Status" = 'Expired'
                  AND a."ReleasedAt" IS NULL
                """, ct);
            await transaction.CommitAsync(ct);
            total += updated;
        } while (updated == _batchSize);

        return total;
    }
}

internal static class OrderExpiryWorkerMetrics
{
    private static readonly Meter Meter = new("Ticketing.Booking");
    private static long _lastRunTimestamp;
    private static long _failures;

    static OrderExpiryWorkerMetrics()
    {
        Meter.CreateObservableGauge("booking_order_expiry_worker_last_run_timestamp_seconds",
            () => Interlocked.Read(ref _lastRunTimestamp), unit: "s");
        Meter.CreateObservableGauge("booking_order_expiry_worker_failures_total",
            () => Interlocked.Read(ref _failures), unit: "runs");
    }

    public static void MarkCompleted() => Interlocked.Exchange(ref _lastRunTimestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    public static void RecordFailure() => Interlocked.Increment(ref _failures);
}
