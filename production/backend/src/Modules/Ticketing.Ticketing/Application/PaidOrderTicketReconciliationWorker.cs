using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Reissues missing tickets for paid orders; TicketIssuer serializes and is idempotent.</summary>
public sealed class PaidOrderTicketReconciliationWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PaidOrderTicketReconciliationWorker> logger) : BackgroundService
{
    private static readonly Meter Meter = new("Ticketing.Ticketing.Reconciliation");
    private static long _overdueOrders;
    private static double _maxPaidToTicketDelaySeconds;
    private static long _issuanceFailures;
    private static long _issuedForNonPaidOrders;
    private static long _ticketQuantityMismatches;
    private static long _revokedTicketsWithCheckIns;
    private readonly bool _enabled = configuration.GetValue("Ticketing:PaidTicketReconciliation:Enabled", true);
    private readonly int _intervalSeconds = Math.Clamp(
        configuration.GetValue("Ticketing:PaidTicketReconciliation:IntervalSeconds", 60), 5, 3600);
    private readonly int _minimumAgeMinutes = Math.Clamp(
        configuration.GetValue("Ticketing:PaidWithoutTicketsAgeMinutes", 5), 1, 1440);
    private readonly int _batchSize = Math.Clamp(
        configuration.GetValue("Ticketing:PaidTicketReconciliation:BatchSize", 50), 1, 500);
    private readonly int _maxAttempts = Math.Clamp(
        configuration.GetValue("Ticketing:PaidTicketReconciliation:MaxAttempts", 10), 1, 10);

    static PaidOrderTicketReconciliationWorker()
    {
        Meter.CreateObservableGauge("orders_paid_without_tickets", () => Interlocked.Read(ref _overdueOrders),
            unit: "orders", description: "Paid orders older than the configured threshold with fewer tickets than items require");
        Meter.CreateObservableGauge("ticketing_paid_to_ticket_delay_max_seconds",
            () => Volatile.Read(ref _maxPaidToTicketDelaySeconds), unit: "s",
            description: "Maximum PaidAt-to-first-ticket CreatedAt delay for paid orders from the last 24 hours");
        Meter.CreateObservableGauge("ticketing_ticket_issuance_failed_orders", () => Interlocked.Read(ref _issuanceFailures),
            unit: "orders", description: "Paid orders parked after reaching the configured issuance retry limit");
        Meter.CreateObservableGauge("ticketing_issued_tickets_for_nonpaid_orders", () => Interlocked.Read(ref _issuedForNonPaidOrders),
            unit: "tickets", description: "Issued tickets whose order is no longer Paid");
        Meter.CreateObservableGauge("ticketing_paid_order_ticket_quantity_mismatches", () => Interlocked.Read(ref _ticketQuantityMismatches),
            unit: "orders", description: "Paid orders whose ticket count differs from item quantities");
        Meter.CreateObservableGauge("ticketing_revoked_tickets_with_checkins", () => Interlocked.Read(ref _revokedTicketsWithCheckIns),
            unit: "tickets", description: "Revoked tickets that still have an authoritative check-in record");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled)
        {
            logger.LogInformation("Paid-order ticket reconciliation worker is disabled.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Paid-order ticket reconciliation failed; it will retry next interval.");
            }

            await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), stoppingToken);
        }
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        if (!booking.Database.IsRelational()) return;

        var connection = (NpgsqlConnection)booking.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) await connection.OpenAsync(ct);

        List<Guid> orderIds;
        long count;
        double maxPaidToTicketDelaySeconds;
        long failureCount;
        long issuedForNonPaidOrders;
        long quantityMismatches;
        long revokedTicketsWithCheckIns;
        try
        {
            await using (var countCommand = new NpgsqlCommand(MissingOrdersSql(countOnly: true), connection))
            {
                countCommand.Parameters.AddWithValue("age_minutes", _minimumAgeMinutes);
                countCommand.Parameters.AddWithValue("exclude_parked", false);
                countCommand.Parameters.AddWithValue("max_attempts", _maxAttempts);
                count = Convert.ToInt64(await countCommand.ExecuteScalarAsync(ct));
            }

            await using (var delayCommand = new NpgsqlCommand(PaidToTicketDelaySql, connection))
            {
                maxPaidToTicketDelaySeconds = Convert.ToDouble(await delayCommand.ExecuteScalarAsync(ct));
            }

            failureCount = await ScalarLongAsync(connection,
                "SELECT COUNT(*) FROM ticket_issuance_failures WHERE \"AttemptCount\" >= @max_attempts",
                "max_attempts", _maxAttempts, ct);
            issuedForNonPaidOrders = await ScalarLongAsync(connection, IssuedForNonPaidOrdersSql, null, 0, ct);
            quantityMismatches = await ScalarLongAsync(connection, PaidOrderQuantityMismatchSql, null, 0, ct);
            revokedTicketsWithCheckIns = await ScalarLongAsync(connection, RevokedTicketCheckInsSql, null, 0, ct);

            await using (var command = new NpgsqlCommand(MissingOrdersSql(countOnly: false, excludeParked: true), connection))
            {
                command.Parameters.AddWithValue("age_minutes", _minimumAgeMinutes);
                command.Parameters.AddWithValue("limit", _batchSize);
                command.Parameters.AddWithValue("exclude_parked", true);
                command.Parameters.AddWithValue("max_attempts", _maxAttempts);
                orderIds = [];
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) orderIds.Add(reader.GetGuid(0));
            }
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }

        Interlocked.Exchange(ref _overdueOrders, count);
        Volatile.Write(ref _maxPaidToTicketDelaySeconds, maxPaidToTicketDelaySeconds);
        Interlocked.Exchange(ref _issuanceFailures, failureCount);
        Interlocked.Exchange(ref _issuedForNonPaidOrders, issuedForNonPaidOrders);
        Interlocked.Exchange(ref _ticketQuantityMismatches, quantityMismatches);
        Interlocked.Exchange(ref _revokedTicketsWithCheckIns, revokedTicketsWithCheckIns);
        if (count > 0)
            logger.LogWarning("Found {OrderCount} paid order(s) older than {AgeMinutes} minutes with missing tickets.",
                count, _minimumAgeMinutes);

        foreach (var orderId in orderIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var issueScope = scopeFactory.CreateAsyncScope();
                var issuer = issueScope.ServiceProvider.GetRequiredService<ITicketIssuer>();
                var result = await issuer.IssueForPaidOrderAsync(orderId, ct);
                var ticketing = issueScope.ServiceProvider.GetRequiredService<TicketingDbContext>();
                await ticketing.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM ticket_issuance_failures WHERE \"OrderId\" = {orderId}", ct);
                logger.LogInformation(
                    "Reconciled paid order {OrderId}: created {Created} ticket(s), found {Existing} existing.",
                    orderId, result.Created, result.AlreadyIssued);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await RecordFailureAsync(orderId, ex.GetType().Name, ct);
                logger.LogError(ex, "Could not issue missing tickets for paid order {OrderId}.", orderId);
            }
        }
    }

    private static string MissingOrdersSql(bool countOnly, bool excludeParked = false)
    {
        var from = """
            FROM "orders" o
            JOIN "order_items" i ON i."OrderId" = o."Id"
            LEFT JOIN "tickets" t ON t."OrderItemId" = i."Id"
            WHERE o."Status" = 'Paid'
              AND o."PaidAt" <= now() - make_interval(mins => @age_minutes)
              AND (NOT @exclude_parked OR NOT EXISTS (
                  SELECT 1 FROM ticket_issuance_failures f
                  WHERE f."OrderId" = o."Id" AND f."AttemptCount" >= @max_attempts
              ))
            GROUP BY o."Id", o."PaidAt"
            HAVING SUM(i."Quantity") > COUNT(t."Id")
            """;
        return countOnly
            ? $"SELECT COUNT(*) FROM (SELECT o.\"Id\" {from}) missing"
            : $"SELECT o.\"Id\" {from} ORDER BY o.\"PaidAt\" LIMIT @limit";
    }

    private async Task RecordFailureAsync(Guid orderId, string errorCode, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TicketingDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO ticket_issuance_failures ("OrderId", "AttemptCount", "LastErrorCode", "LastFailedAt")
                VALUES ({orderId}, 1, {errorCode}, now())
                ON CONFLICT ("OrderId") DO UPDATE SET
                    "AttemptCount" = ticket_issuance_failures."AttemptCount" + 1,
                    "LastErrorCode" = EXCLUDED."LastErrorCode",
                    "LastFailedAt" = now()
                """, ct);
        }
        catch (Exception persistenceError) when (persistenceError is not OperationCanceledException)
        {
            logger.LogError(persistenceError, "Could not persist ticket issuance failure state for order {OrderId}.", orderId);
        }
    }

    private static async Task<long> ScalarLongAsync(
        NpgsqlConnection connection, string sql, string? parameterName, int parameterValue, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (parameterName is not null) command.Parameters.AddWithValue(parameterName, parameterValue);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    private const string IssuedForNonPaidOrdersSql = """
        SELECT COUNT(*) FROM tickets t
        JOIN order_items i ON i."Id" = t."OrderItemId"
        JOIN orders o ON o."Id" = i."OrderId"
        WHERE t."Status" = 'Issued' AND o."Status" <> 'Paid'
        """;

    private const string PaidOrderQuantityMismatchSql = """
        SELECT COUNT(*) FROM (
            SELECT required."OrderId"
            FROM (
                SELECT i."OrderId", SUM(i."Quantity") AS "Required"
                FROM order_items i
                JOIN orders o ON o."Id" = i."OrderId"
                WHERE o."Status" = 'Paid'
                GROUP BY i."OrderId"
            ) required
            LEFT JOIN (
                SELECT i."OrderId", COUNT(t."Id") AS "Issued"
                FROM order_items i
                LEFT JOIN tickets t ON t."OrderItemId" = i."Id"
                GROUP BY i."OrderId"
            ) issued ON issued."OrderId" = required."OrderId"
            WHERE required."Required" <> COALESCE(issued."Issued", 0)
        ) mismatches
        """;

    private const string RevokedTicketCheckInsSql = """
        SELECT COUNT(*) FROM tickets t
        JOIN check_ins c ON c."TicketId" = t."Id"
        WHERE t."Status" = 'Revoked'
        """;

    private const string PaidToTicketDelaySql = """
        SELECT COALESCE(MAX(GREATEST(0, EXTRACT(EPOCH FROM first_ticket."CreatedAt" - o."PaidAt"))), 0)
        FROM "orders" o
        JOIN LATERAL (
            SELECT MIN(t."CreatedAt") AS "CreatedAt"
            FROM "order_items" i
            JOIN "tickets" t ON t."OrderItemId" = i."Id"
            WHERE i."OrderId" = o."Id"
        ) first_ticket ON first_ticket."CreatedAt" IS NOT NULL
        WHERE o."PaidAt" IS NOT NULL
          AND o."PaidAt" >= now() - interval '24 hours'
        """;
}
