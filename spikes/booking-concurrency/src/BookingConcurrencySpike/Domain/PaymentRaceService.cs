using Dapper;
using BookingConcurrencySpike.Data;
using BookingConcurrencySpike.Models;
using Npgsql;

namespace BookingConcurrencySpike.Domain;

/// <summary>
/// Simulates and verifies the payment expiry race condition.
///
/// Scenario:
///   1. Order is created with a short expiry (e.g. 1 second for testing)
///   2. A simulated payment success arrives AFTER order.expires_at has passed
///   3. Expected outcome: order transitions to LATE_SUCCESS_REFUND_PENDING
///   4. No ticket is issued; inventory is NOT reclaimed automatically
/// </summary>
public class PaymentRaceService(SpikeDb db, ILogger<PaymentRaceService> logger)
{
    /// <summary>
    /// Process a payment success event.
    /// If order is still PendingPayment and not expired → mark Paid.
    /// If order is expired → create LateSuccessRefundPending; do NOT reclaim inventory.
    /// </summary>
    public async Task<PaymentProcessingResult> ProcessPaymentSuccessAsync(
        Guid orderId,
        string providerEventId,
        long amountMinor,
        string currency,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = (NpgsqlConnection)await db.OpenConnectionAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted, ct);

            // Dedup: reject already-processed events
            const string dedupSql = """
                SELECT id FROM payment_events
                WHERE provider = 'VNPAY' AND provider_event_id = @EventId
                """;
            var existingEventId = await conn.ExecuteScalarAsync<Guid?>(
                dedupSql, new { EventId = providerEventId }, tx);

            if (existingEventId.HasValue)
            {
                await tx.CommitAsync(ct);
                return new PaymentProcessingResult(
                    PaymentOutcome.DuplicateEvent,
                    "Duplicate payment event; already processed");
            }

            // Lock the order
            const string lockOrderSql = """
                SELECT id, hold_id, actor_id, status, amount_minor, currency, expires_at, paid_at, created_at
                FROM orders
                WHERE id = @OrderId
                FOR UPDATE
                """;
            var order = await conn.QuerySingleOrDefaultAsync<Order>(lockOrderSql, new { OrderId = orderId }, tx);

            if (order is null)
            {
                // Log event as unknown order; do not transition anything
                await InsertPaymentEventAsync(conn, tx, providerEventId, null, amountMinor, currency, "UNKNOWN_ORDER");
                await tx.CommitAsync(ct);
                return new PaymentProcessingResult(PaymentOutcome.UnknownOrder, $"Order {orderId} not found");
            }

            // Verify amount
            if (order.amount_minor != amountMinor || order.currency != currency)
            {
                await InsertPaymentEventAsync(conn, tx, providerEventId, orderId, amountMinor, currency, "AMOUNT_MISMATCH");
                await tx.CommitAsync(ct);
                return new PaymentProcessingResult(PaymentOutcome.AmountMismatch,
                    $"Expected {order.amount_minor} {order.currency}, got {amountMinor} {currency}");
            }

            // Already paid → idempotent
            if (order.status == "PAID")
            {
                await InsertPaymentEventAsync(conn, tx, providerEventId, orderId, amountMinor, currency, "ALREADY_PAID");
                await tx.CommitAsync(ct);
                return new PaymentProcessingResult(PaymentOutcome.AlreadyPaid, "Order already paid");
            }

            // Get DB-authoritative time
            var dbNow = await SpikeDb.GetDbNowAsync(conn, tx);

            string newStatus;
            string outcome;
            PaymentOutcome paymentOutcome;

            if (order.expires_at > dbNow && order.status == "PENDING_PAYMENT")
            {
                // Happy path: pay the order, mark inventory SOLD
                newStatus = "PAID";
                outcome = "PAID";
                paymentOutcome = PaymentOutcome.Paid;

                const string markPaidSql = """
                    UPDATE orders SET status = 'PAID', paid_at = @DbNow WHERE id = @OrderId
                    """;
                await conn.ExecuteAsync(markPaidSql, new { DbNow = dbNow, OrderId = orderId }, tx);

                // Mark inventory units SOLD (via hold_items)
                const string markSoldSql = """
                    UPDATE inventory_units iu
                    SET status = 'SOLD', active_hold_id = NULL, hold_expires_at = NULL,
                        sold_at = @DbNow, version = version + 1
                    FROM hold_items hi
                    JOIN holds h ON h.id = hi.hold_id
                    WHERE hi.inventory_unit_id = iu.id
                      AND h.id = @HoldId
                    """;
                await conn.ExecuteAsync(markSoldSql, new { DbNow = dbNow, HoldId = order.hold_id }, tx);

                logger.LogInformation("Payment success for order {OrderId}. Marked PAID.", orderId);
            }
            else
            {
                // LATE payment: order expired → LateSuccessRefundPending
                // CRITICAL: Do NOT reclaim inventory; do NOT issue tickets
                newStatus = "LATE_SUCCESS_REFUND_PENDING";
                outcome = "LATE_SUCCESS_REFUND_PENDING";
                paymentOutcome = PaymentOutcome.LateSuccessRefundPending;

                const string markLateSql = """
                    UPDATE orders SET status = 'LATE_SUCCESS_REFUND_PENDING' WHERE id = @OrderId
                    """;
                await conn.ExecuteAsync(markLateSql, new { OrderId = orderId }, tx);

                logger.LogWarning(
                    "Late payment success for order {OrderId}. Order expired at {ExpiresAt}, db_now={DbNow}. Outcome: LATE_SUCCESS_REFUND_PENDING",
                    orderId, order.expires_at, dbNow);
            }

            await InsertPaymentEventAsync(conn, tx, providerEventId, orderId, amountMinor, currency, outcome);
            await tx.CommitAsync(ct);

            return new PaymentProcessingResult(paymentOutcome,
                $"Order {orderId} transitioned to {newStatus}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error processing payment for order {OrderId}", orderId);
            throw;
        }
    }

    private static async Task InsertPaymentEventAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string providerEventId,
        Guid? orderId,
        long amountMinor,
        string currency,
        string outcome)
    {
        const string sql = """
            INSERT INTO payment_events
                (provider, provider_event_id, order_id, event_type, amount_minor, currency, outcome, processed_at)
            VALUES
                ('VNPAY', @EventId, @OrderId, 'PAYMENT_SUCCESS', @Amount, @Currency, @Outcome, NOW())
            ON CONFLICT (provider, provider_event_id) DO NOTHING
            """;

        await conn.ExecuteAsync(sql,
            new { EventId = providerEventId, OrderId = orderId, Amount = amountMinor, Currency = currency, Outcome = outcome },
            tx);
    }
}

public enum PaymentOutcome
{
    Paid,
    LateSuccessRefundPending,
    AlreadyPaid,
    DuplicateEvent,
    UnknownOrder,
    AmountMismatch
}

public record PaymentProcessingResult(PaymentOutcome Outcome, string Message);
