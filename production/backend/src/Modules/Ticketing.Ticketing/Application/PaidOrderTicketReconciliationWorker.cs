using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Schedules Outbox nudges for paid orders missing tickets; the RabbitMQ worker issues them.</summary>
public sealed class PaidOrderTicketReconciliationWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PaidOrderTicketReconciliationWorker> logger) : BackgroundService
{
    private const int BookingReadBatchSize = 500;
    private const string OutboxScheduled = "ticket_issuance_outbox_scheduled";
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
        Meter.CreateObservableGauge("ticketing_paid_order_ticket_quantity_mismatches", () => Interlocked.Read(ref _ticketQuantityMismatches),
            unit: "orders", description: "Paid orders whose ticket count differs from item quantities");
        Meter.CreateObservableGauge("ticketing_ticket_issuance_failed_orders", () => Interlocked.Read(ref _issuanceFailures),
            unit: "orders", description: "Paid orders parked after reaching the configured issuance retry limit");
        Meter.CreateObservableGauge("ticketing_issued_tickets_for_nonpaid_orders", () => Interlocked.Read(ref _issuedForNonPaidOrders),
            unit: "tickets", description: "Issued tickets whose order is no longer Paid");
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
        var ticketing = scope.ServiceProvider.GetRequiredService<TicketingDbContext>();
        if (!ticketing.Database.IsRelational()) return;

        var booking = scope.ServiceProvider.GetRequiredService<IBookingTicketDataReader>();
        var now = DateTime.UtcNow;
        var overdueBefore = now.AddMinutes(-_minimumAgeMinutes);
        var delaySince = now.AddHours(-24);
        var failureCount = await ticketing.TicketIssuanceFailures
            .CountAsync(failure => failure.AttemptCount >= _maxAttempts, ct);
        var parkedOrderIds = await ticketing.TicketIssuanceFailures.AsNoTracking()
            .Where(failure => failure.AttemptCount >= _maxAttempts)
            .Select(failure => failure.OrderId)
            .ToHashSetAsync(ct);
        var scheduledOrderIds = await ticketing.TicketIssuanceFailures.AsNoTracking()
            .Where(failure => failure.LastErrorCode == OutboxScheduled)
            .Select(failure => failure.OrderId)
            .ToHashSetAsync(ct);
        var issuedForNonPaidOrders = await CountIssuedForNonPaidOrdersAsync(ticketing, booking, ct);
        var revokedTicketsWithCheckIns = await ScalarLongAsync(ticketing, RevokedTicketCheckInsSql, ct);

        long count = 0;
        long quantityMismatches = 0;
        double maxPaidToTicketDelaySeconds = 0;
        var candidates = new SortedSet<OrderCandidate>(OrderCandidateComparer.Instance);
        Guid? cursor = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var orders = await booking.GetOrderTicketReconciliationBatchAsync(
                cursor, delaySince, BookingReadBatchSize, ct);
            if (orders.Count == 0) break;

            var orderItemIds = orders.SelectMany(order => order.Items)
                .Select(item => item.Id).Distinct().ToArray();
            var ticketFacts = await LoadTicketFactsAsync(ticketing, orderItemIds, ct);
            foreach (var order in orders)
            {
                var required = order.Items.Sum(item => (long)item.Quantity);
                long issued = 0;
                DateTime? firstTicketAt = null;
                foreach (var item in order.Items)
                {
                    if (!ticketFacts.TryGetValue(item.Id, out var facts)) continue;
                    issued += facts.Count;
                    if (firstTicketAt is null || facts.FirstCreatedAt < firstTicketAt)
                        firstTicketAt = facts.FirstCreatedAt;
                }

                if (order.Status == OrderStatus.Paid && issued != required) quantityMismatches++;
                if (order.PaidAt is not DateTime paidAt) continue;

                if (order.Status == OrderStatus.Paid && paidAt <= overdueBefore && required > issued)
                {
                    count++;
                    if (!parkedOrderIds.Contains(order.OrderId) && !scheduledOrderIds.Contains(order.OrderId))
                    {
                        candidates.Add(new OrderCandidate(paidAt, order.OrderId));
                        if (candidates.Count > _batchSize) candidates.Remove(candidates.Last());
                    }
                }

                if (paidAt >= delaySince && firstTicketAt is DateTime first)
                    maxPaidToTicketDelaySeconds = Math.Max(
                        maxPaidToTicketDelaySeconds, Math.Max(0, (first - paidAt).TotalSeconds));
            }

            cursor = orders[^1].OrderId;
            if (orders.Count < BookingReadBatchSize) break;
        }
        var orderIds = candidates.Select(candidate => candidate.OrderId).ToList();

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
                if (await QueueReconciliationAsync(orderId, ct))
                    logger.LogInformation("Queued ticket issuance reconciliation for paid order {OrderId}.", orderId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await RecordFailureAsync(orderId, ex.GetType().Name, ct);
                logger.LogError(ex, "Could not queue missing ticket issuance for paid order {OrderId}.", orderId);
            }
        }
    }

    private async Task<bool> QueueReconciliationAsync(Guid orderId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<TicketingDbContext>();
        var uow = services.GetRequiredService<ICrossModuleUnitOfWork>();
        var outbox = services.GetRequiredService<IOutboxRepository>();
        await uow.BeginAsync(ct);
        uow.Enlist(db);

        try
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO ticket_issuance_failures ("OrderId", "AttemptCount", "LastErrorCode", "LastFailedAt")
                VALUES (@order_id, 1, @scheduled, now())
                ON CONFLICT ("OrderId") DO UPDATE SET
                    "LastErrorCode" = EXCLUDED."LastErrorCode",
                    "LastFailedAt" = now()
                WHERE ticket_issuance_failures."AttemptCount" < @max_attempts
                  AND ticket_issuance_failures."LastErrorCode" <> @scheduled
                RETURNING "OrderId"
                """, uow.Connection!, uow.Transaction);
            command.Parameters.AddWithValue("order_id", orderId);
            command.Parameters.AddWithValue("scheduled", OutboxScheduled);
            command.Parameters.AddWithValue("max_attempts", _maxAttempts);
            if (await command.ExecuteScalarAsync(ct) is not Guid)
            {
                await uow.RollbackAsync(ct);
                return false;
            }

            await outbox.WriteAsync("order", orderId.ToString("D"), "payment.confirmed",
                new { orderId }, uow.Connection!, uow.Transaction, ct);
            await uow.CommitAsync(ct);
            return true;
        }
        catch
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<long> CountIssuedForNonPaidOrdersAsync(
        TicketingDbContext ticketing, IBookingTicketDataReader booking, CancellationToken ct)
    {
        long count = 0;
        Guid? cursor = null;
        while (true)
        {
            var query = ticketing.Tickets.AsNoTracking()
                .Where(ticket => ticket.Status == TicketStatus.Issued)
                .GroupBy(ticket => ticket.OrderItemId)
                .Select(group => new { OrderItemId = group.Key, Count = group.LongCount() });
            if (cursor is Guid afterOrderItemId)
                query = query.Where(item => item.OrderItemId.CompareTo(afterOrderItemId) > 0);

            var batch = await query.OrderBy(item => item.OrderItemId)
                .Take(BookingReadBatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0) break;
            var details = await booking.GetDetailsByOrderItemIdsAsync(
                batch.Select(item => item.OrderItemId).ToArray(), ct);
            foreach (var item in batch)
                if (details.TryGetValue(item.OrderItemId, out var order) && order.Status != OrderStatus.Paid)
                    count += item.Count;

            cursor = batch[^1].OrderItemId;
            if (batch.Count < BookingReadBatchSize) break;
        }
        return count;
    }

    private async Task<Dictionary<Guid, TicketItemFacts>> LoadTicketFactsAsync(
        TicketingDbContext ticketing, IReadOnlyCollection<Guid> orderItemIds, CancellationToken ct)
    {
        var facts = new Dictionary<Guid, TicketItemFacts>();
        foreach (var batch in orderItemIds.Chunk(BookingReadBatchSize))
        {
            var rows = await ticketing.Tickets.AsNoTracking()
                .Where(ticket => batch.Contains(ticket.OrderItemId))
                .GroupBy(ticket => ticket.OrderItemId)
                .Select(group => new TicketItemFacts(
                    group.Key, group.LongCount(), group.Min(ticket => ticket.CreatedAt)))
                .ToListAsync(ct);
            foreach (var row in rows) facts.Add(row.OrderItemId, row);
        }
        return facts;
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

    private static Task<long> ScalarLongAsync(
        TicketingDbContext ticketing, string sql, CancellationToken ct) =>
        ticketing.Database.SqlQueryRaw<long>(sql).SingleAsync(ct);

    private const string RevokedTicketCheckInsSql = """
        SELECT COUNT(*) AS "Value" FROM tickets t
        JOIN check_ins c ON c."TicketId" = t."Id"
        WHERE t."Status" = 'Revoked'
        """;

    private sealed record TicketItemFacts(Guid OrderItemId, long Count, DateTime FirstCreatedAt);
    private sealed record OrderCandidate(DateTime PaidAt, Guid OrderId);

    private sealed class OrderCandidateComparer : IComparer<OrderCandidate>
    {
        public static OrderCandidateComparer Instance { get; } = new();

        public int Compare(OrderCandidate? x, OrderCandidate? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var paidAt = x.PaidAt.CompareTo(y.PaidAt);
            return paidAt != 0 ? paidAt : x.OrderId.CompareTo(y.OrderId);
        }
    }
}
