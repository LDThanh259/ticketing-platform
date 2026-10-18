using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.PaymentSettlement;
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
    private readonly IBookingPaymentState _bookingState;
    private readonly ICatalogEventReader _catalog;
    private readonly PaymentReconciliationOptions _options;
    private readonly ILogger<PaymentCancellationRefundConsumer> _logger;
    private readonly IServiceScopeFactory _scopes;

    public PaymentCancellationRefundConsumer(
        string eventType,
        PaymentDbContext payments,
        IBookingPaymentState bookingState,
        ICatalogEventReader catalog,
        PaymentReconciliationOptions options,
        ILogger<PaymentCancellationRefundConsumer> logger,
        IServiceScopeFactory scopes)
    {
        EventType = eventType;
        _payments = payments;
        _bookingState = bookingState;
        _catalog = catalog;
        _options = options;
        _logger = logger;
        _scopes = scopes;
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

        var paidOrderIds = await _bookingState.GetPaidOrderIdsByShowIdsAsync(showIds, ct);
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
        await using var scope = _scopes.CreateAsyncScope();
        var payments = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var bookingState = scope.ServiceProvider.GetRequiredService<IBookingPaymentState>();
        var uow = scope.ServiceProvider.GetRequiredService<Ticketing.Infrastructure.Persistence.ICrossModuleUnitOfWork>();
        var useUnitOfWork = payments.Database.IsRelational();
        if (useUnitOfWork)
        {
            await uow.BeginAsync(ct);
            uow.Enlist(payments);
        }

        try
        {
            var attempt = await payments.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
            if (attempt is null || attempt.Status != PaymentStatus.Paid) return;
            if (useUnitOfWork)
            {
                await LockAsync(uow.Connection!, uow.Transaction!,
                    """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", attempt.Id, ct);
                await payments.Entry(attempt).ReloadAsync(ct);
                if (attempt.Status != PaymentStatus.Paid)
                {
                    await uow.RollbackAsync(ct);
                    return;
                }
            }

            var order = await bookingState.LockOrderForRefundRequestAsync(attempt.OrderId, ct);
            var payoutConfirmed = order?.IsPayoutConfirmed == true;

            var exception = await payments.PaymentExceptions.SingleOrDefaultAsync(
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
                    RefundReason = PaymentRefundReason.OrganizerCancelled,
                    ProviderReference = attempt.ProviderReference, Status = PaymentExceptionStatus.Pending,
                    CreatedAt = DateTime.UtcNow
                };
                payments.PaymentExceptions.Add(exception);
            }
            else if (exception.Status != PaymentExceptionStatus.Pending)
            {
                if (useUnitOfWork)
                {
                    await uow.RollbackAsync(ct);
                }
                return;
            }

            exception.RefundReason ??= PaymentRefundReason.OrganizerCancelled;
            attempt.RefundReason ??= PaymentRefundReason.OrganizerCancelled;

            if (exception.ProviderRefundReference is null)
                exception.Reason = Truncate($"{reasonPrefix}{reason}");

            if (payoutConfirmed)
            {
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "cancellation_refund_blocked_payout_confirmed";
                attempt.RequiresManualReview = true;
                _logger.LogError("Cancellation refund requires manual review because payout is confirmed for order {OrderId}.", attempt.OrderId);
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

            if (!payoutConfirmed && order?.IsPaid == true)
                await bookingState.TryMarkRefundPendingAsync(attempt.OrderId, ct);
            await payments.SaveChangesAsync(ct);
            if (useUnitOfWork)
                await uow.CommitAsync(ct);
        }
        catch
        {
            if (useUnitOfWork) await uow.RollbackAsync(ct);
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
        await using var scope = _scopes.CreateAsyncScope();
        var payments = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var bookingState = scope.ServiceProvider.GetRequiredService<IBookingPaymentState>();
        var uow = scope.ServiceProvider.GetRequiredService<Ticketing.Infrastructure.Persistence.ICrossModuleUnitOfWork>();
        var useUnitOfWork = payments.Database.IsRelational();
        if (useUnitOfWork)
        {
            await uow.BeginAsync(ct);
            uow.Enlist(payments);
        }

        try
        {
            var attempt = await payments.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
            if (attempt is null || attempt.Status != PaymentStatus.Paid) return;
            if (useUnitOfWork)
            {
                await LockAsync(uow.Connection!, uow.Transaction!,
                    """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", attempt.Id, ct);
                await payments.Entry(attempt).ReloadAsync(ct);
                if (attempt.Status != PaymentStatus.Paid) return;
            }

            var exception = await payments.PaymentExceptions.SingleOrDefaultAsync(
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
                payments.PaymentExceptions.Add(exception);
            }
            exception.Reason = Truncate($"{reasonPrefix}{reason}");
            exception.RefundReason ??= PaymentRefundReason.OrganizerCancelled;
            exception.RequiresManualReview = true;
            attempt.RefundReason ??= PaymentRefundReason.OrganizerCancelled;
            attempt.RequiresManualReview = true;

            var order = await bookingState.LockOrderForRefundRequestAsync(attempt.OrderId, ct);
            if (order?.IsPayoutConfirmed == true)
                exception.ReconciliationNote = Truncate($"cancellation_refund_blocked_payout_confirmed;queue_failed:{failure.GetType().Name}");
            else
            {
                exception.ReconciliationNote = Truncate($"cancellation_refund_queue_failed:{failure.GetType().Name}");
                if (order?.IsPaid == true)
                    await bookingState.TryMarkRefundPendingAsync(attempt.OrderId, ct);
            }
            await payments.SaveChangesAsync(ct);
            if (useUnitOfWork) await uow.CommitAsync(ct);
        }
        catch
        {
            if (useUnitOfWork) await uow.RollbackAsync(ct);
            throw;
        }
    }

    private static string Truncate(string value) => value.Length <= 1000 ? value : value[..1000];
}
