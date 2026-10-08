using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Reissues missing tickets for paid orders; TicketIssuer serializes and is idempotent.</summary>
public sealed class PaidOrderTicketReconciliationWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PaidOrderTicketReconciliationWorker> logger) : BackgroundService
{
    private static readonly Meter Meter = new("Ticketing.Ticketing.Reconciliation");
    private static long _overdueOrders;
    private readonly bool _enabled = configuration.GetValue("Ticketing:PaidTicketReconciliation:Enabled", true);
    private readonly int _intervalSeconds = Math.Clamp(
        configuration.GetValue("Ticketing:PaidTicketReconciliation:IntervalSeconds", 60), 5, 3600);
    private readonly int _minimumAgeMinutes = Math.Clamp(
        configuration.GetValue("Ticketing:PaidWithoutTicketsAgeMinutes", 5), 1, 1440);
    private readonly int _batchSize = Math.Clamp(
        configuration.GetValue("Ticketing:PaidTicketReconciliation:BatchSize", 50), 1, 500);

    static PaidOrderTicketReconciliationWorker()
    {
        Meter.CreateObservableGauge("orders_paid_without_tickets", () => Interlocked.Read(ref _overdueOrders),
            unit: "orders", description: "Paid orders older than the configured threshold with fewer tickets than items require");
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
        try
        {
            await using (var countCommand = new NpgsqlCommand(MissingOrdersSql(countOnly: true), connection))
            {
                countCommand.Parameters.AddWithValue("age_minutes", _minimumAgeMinutes);
                count = Convert.ToInt64(await countCommand.ExecuteScalarAsync(ct));
            }

            await using (var command = new NpgsqlCommand(MissingOrdersSql(countOnly: false), connection))
            {
                command.Parameters.AddWithValue("age_minutes", _minimumAgeMinutes);
                command.Parameters.AddWithValue("limit", _batchSize);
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
                logger.LogError(ex, "Could not issue missing tickets for paid order {OrderId}.", orderId);
            }
        }
    }

    private static string MissingOrdersSql(bool countOnly)
    {
        var from = """
            FROM "orders" o
            JOIN "order_items" i ON i."OrderId" = o."Id"
            LEFT JOIN "tickets" t ON t."OrderItemId" = i."Id"
            WHERE o."Status" = 'Paid'
              AND o."PaidAt" <= now() - make_interval(mins => @age_minutes)
            GROUP BY o."Id", o."PaidAt"
            HAVING SUM(i."Quantity") > COUNT(t."Id")
            """;
        return countOnly
            ? $"SELECT COUNT(*) FROM (SELECT o.\"Id\" {from}) missing"
            : $"SELECT o.\"Id\" {from} ORDER BY o.\"PaidAt\" LIMIT @limit";
    }
}
