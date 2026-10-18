using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Infrastructure;

/// <summary>Queues one idempotent refund exception for every paid order affected by catalog cancellation.</summary>
public sealed class PaymentCancellationRefundConsumer : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public const string ConsumerName = "payment:catalog-cancellation-refund";
    private readonly PaymentDbContext _payments;
    private readonly BookingDbContext _booking;
    private readonly ICatalogEventReader _catalog;
    private readonly PaymentReconciliationOptions _options;
    private readonly ILogger<PaymentCancellationRefundConsumer> _logger;

    public PaymentCancellationRefundConsumer(
        string eventType,
        PaymentDbContext payments,
        BookingDbContext booking,
        ICatalogEventReader catalog,
        PaymentReconciliationOptions options,
        ILogger<PaymentCancellationRefundConsumer> logger)
    {
        EventType = eventType;
        _payments = payments;
        _booking = booking;
        _catalog = catalog;
        _options = options;
        _logger = logger;
    }

    public string EventType { get; }

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        Guid[] showIds;
        string reasonPrefix;
        string reason;
        if (message.EventType == CatalogEventTypes.EventCancelled)
        {
            var evt = JsonSerializer.Deserialize<EventCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("EventCancelled payload is empty.");
            showIds = (await _catalog.GetShowIdsByEventAsync(evt.EventId, ct)).ToArray();
            reasonPrefix = PaymentExceptionTypes.EventCancellationRefundReasonPrefix;
            reason = evt.Reason;
        }
        else if (message.EventType == CatalogEventTypes.ShowCancelled)
        {
            var evt = JsonSerializer.Deserialize<ShowCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("ShowCancelled payload is empty.");
            showIds = [evt.ShowId];
            reasonPrefix = PaymentExceptionTypes.ShowCancellationRefundReasonPrefix;
            reason = "Show cancelled";
        }
        else
        {
            throw new InvalidOperationException($"Unsupported cancellation event {message.EventType}.");
        }

        if (showIds.Length == 0) return;

        var paidOrderIds = await (
            from order in _booking.Orders.AsNoTracking()
            join hold in _booking.Holds.AsNoTracking() on order.HoldId equals hold.Id
            where order.Status == OrderStatus.Paid && showIds.Contains(hold.ShowId)
            select order.Id).ToListAsync(ct);
        if (paidOrderIds.Count == 0) return;

        var processed = 0;
        var failuresWithoutDurableReview = new List<Exception>();
        Guid? cursor = null;
        const int pageSize = 100;
        while (true)
        {
            var attemptsQuery = _payments.PaymentAttempts.AsNoTracking()
                .Where(attempt => paidOrderIds.Contains(attempt.OrderId) && attempt.Status == PaymentStatus.Paid);
            if (cursor is Guid afterId)
                attemptsQuery = attemptsQuery.Where(attempt => attempt.Id > afterId);
            var attemptIds = await attemptsQuery.OrderBy(attempt => attempt.Id)
                .Take(pageSize).Select(attempt => attempt.Id).ToListAsync(ct);
            if (attemptIds.Count == 0) break;

            foreach (var attemptId in attemptIds)
            {
                try
                {
                    await QueueRefundAsync(attemptId, reasonPrefix, reason, ct);
                    processed++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Could not queue cancellation refund for attempt {AttemptId}; recording manual review and continuing the batch.", attemptId);
                    try
                    {
                        await RecordQueueFailureForManualReviewAsync(attemptId, reasonPrefix, reason, ex, ct);
                        processed++;
                    }
                    catch (Exception reviewError) when (reviewError is not OperationCanceledException)
                    {
                        _logger.LogError(reviewError, "Could not persist cancellation refund manual review for attempt {AttemptId}.", attemptId);
                        failuresWithoutDurableReview.Add(reviewError);
                    }
                }
            }
            cursor = attemptIds[^1];
        }

        if (failuresWithoutDurableReview.Count > 0)
            throw new AggregateException("Some cancellation refunds could not be recorded for manual review.",
                failuresWithoutDurableReview);

        _logger.LogInformation(
            "Cancellation {EventType} processed {Count} paid payment attempt(s) in cursor batches; unsupported providers, disabled automation, and item errors require manual review.",
            message.EventType, processed);
    }

    private async Task QueueRefundAsync(Guid attemptId, string reasonPrefix, string reason, CancellationToken ct)
    {
        _payments.ChangeTracker.Clear();
        _booking.ChangeTracker.Clear();
        var attempt = await _payments.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null || attempt.Status != PaymentStatus.Paid) return;

        var useUnitOfWork = _payments.Database.IsRelational() && _booking.Database.IsRelational();
        await using var transaction = useUnitOfWork
            ? await _payments.Database.BeginTransactionAsync(ct)
            : null;
        if (useUnitOfWork)
        {
            _booking.Database.SetDbConnection(_payments.Database.GetDbConnection());
            _booking.Database.UseTransaction(transaction!.GetDbTransaction());
        }

        try
        {
            if (useUnitOfWork)
            {
                await LockAsync((Npgsql.NpgsqlConnection)_payments.Database.GetDbConnection(),
                    (Npgsql.NpgsqlTransaction)transaction!.GetDbTransaction(),
                    """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", attempt.Id, ct);
                await _payments.Entry(attempt).ReloadAsync(ct);
                if (attempt.Status != PaymentStatus.Paid)
                {
                    await transaction!.RollbackAsync(ct);
                    _booking.Database.UseTransaction((System.Data.Common.DbTransaction?)null);
                    return;
                }
            }

            if (useUnitOfWork)
                await LockAsync((Npgsql.NpgsqlConnection)_payments.Database.GetDbConnection(),
                    (Npgsql.NpgsqlTransaction)transaction!.GetDbTransaction(),
                    """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""", attempt.OrderId, ct);
            var order = await _booking.Orders.SingleOrDefaultAsync(x => x.Id == attempt.OrderId, ct);
            if (order is not null && useUnitOfWork) await _booking.Entry(order).ReloadAsync(ct);
            var payoutConfirmed = order?.PayoutStatus == PayoutStatus.PayoutConfirmed;

            var exception = await _payments.PaymentExceptions.SingleOrDefaultAsync(
                item => item.PaymentAttemptId == attempt.Id
                    && item.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);
            if (exception is null)
            {
                var requestId = Guid.NewGuid().ToString("N");
                exception = new PaymentException
                {
                    Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id,
                    Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
                    IdempotencyKey = requestId, ProviderRequestId = requestId,
                    Reason = Truncate($"{reasonPrefix}{reason}"), AmountMinor = attempt.AmountMinor,
                    RefundReason = RefundReason.OrganizerCancelled,
                    ProviderReference = attempt.ProviderReference, Status = PaymentExceptionStatus.Pending,
                    CreatedAt = DateTime.UtcNow
                };
                _payments.PaymentExceptions.Add(exception);
            }
            else if (exception.Status != PaymentExceptionStatus.Pending)
            {
                if (useUnitOfWork)
                {
                    await transaction!.RollbackAsync(ct);
                    _booking.Database.UseTransaction((System.Data.Common.DbTransaction?)null);
                }
                return;
            }

            exception.RefundReason ??= RefundReason.OrganizerCancelled;
            attempt.RefundReason ??= RefundReason.OrganizerCancelled;

            if (exception.ProviderRefundReference is null)
                exception.Reason = Truncate($"{reasonPrefix}{reason}");

            if (payoutConfirmed)
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "cancellation_refund_blocked_payout_confirmed";
                attempt.RequiresManualReview = true;
                _logger.LogError("Cancellation refund requires manual review because payout is confirmed for order {OrderId}.", order!.Id);
            }
            else if (!_options.AutoRefundEventCancellation)
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "automatic_event_cancellation_refund_disabled";
            }
            else if (!string.Equals(attempt.Provider, "PayPal", StringComparison.OrdinalIgnoreCase))
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = $"refund_provider_not_supported:{attempt.Provider}";
            }
            else if (string.IsNullOrWhiteSpace(attempt.ProviderTransactionReference))
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "missing_provider_capture_reference";
            }

            if (!payoutConfirmed && order?.Status == OrderStatus.Paid) order.Status = OrderStatus.RefundPending;
            await _payments.SaveChangesAsync(ct);
            await _booking.SaveChangesAsync(ct);
            if (useUnitOfWork)
            {
                await transaction!.CommitAsync(ct);
                _booking.Database.UseTransaction((System.Data.Common.DbTransaction?)null);
            }
        }
        catch
        {
            if (useUnitOfWork)
            {
                await transaction!.RollbackAsync(ct);
                _booking.Database.UseTransaction((System.Data.Common.DbTransaction?)null);
            }
            throw;
        }
    }

    private static async Task LockAsync(
        Npgsql.NpgsqlConnection connection, Npgsql.NpgsqlTransaction transaction,
        string sql, Guid id, CancellationToken ct)
    {
        await using var command = new Npgsql.NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new Npgsql.NpgsqlParameter("id", id));
        await command.ExecuteScalarAsync(ct);
    }

    private async Task RecordQueueFailureForManualReviewAsync(
        Guid attemptId, string reasonPrefix, string reason, Exception failure, CancellationToken ct)
    {
        _payments.ChangeTracker.Clear();
        _booking.ChangeTracker.Clear();
        var attempt = await _payments.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null || attempt.Status != PaymentStatus.Paid) return;

        var exception = await _payments.PaymentExceptions.SingleOrDefaultAsync(
            item => item.PaymentAttemptId == attempt.Id
                && item.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);
        if (exception is null)
        {
            var requestId = Guid.NewGuid().ToString("N");
            exception = new PaymentException
            {
                Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id,
                Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
                IdempotencyKey = requestId, ProviderRequestId = requestId,
                AmountMinor = attempt.AmountMinor, ProviderReference = attempt.ProviderReference,
                Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
            };
            _payments.PaymentExceptions.Add(exception);
        }
        exception.Reason = Truncate($"{reasonPrefix}{reason}");
        exception.RefundReason ??= RefundReason.OrganizerCancelled;
        exception.RequiresManualReview = true;
        attempt.RefundReason ??= RefundReason.OrganizerCancelled;
        attempt.RequiresManualReview = true;

        var order = await _booking.Orders.SingleOrDefaultAsync(x => x.Id == attempt.OrderId, ct);
        if (order?.PayoutStatus == PayoutStatus.PayoutConfirmed)
            exception.ReconciliationNote = Truncate($"cancellation_refund_blocked_payout_confirmed;queue_failed:{failure.GetType().Name}");
        else
        {
            exception.ReconciliationNote = Truncate($"cancellation_refund_queue_failed:{failure.GetType().Name}");
            if (order?.Status == OrderStatus.Paid) order.Status = OrderStatus.RefundPending;
        }
        await _payments.SaveChangesAsync(ct);
        await _booking.SaveChangesAsync(ct);
    }

    private static string Truncate(string value) => value.Length <= 1000 ? value : value[..1000];
}
