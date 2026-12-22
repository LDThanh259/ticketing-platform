using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Application;

/// <summary>
/// Công việc đã được webhook PayPal xác minh chữ ký (ingress đã verify rồi mới ghi).
/// Chỉ chứa dữ liệu đã chuẩn hóa; KHÔNG chứa chữ ký, header hay raw payload provider.
/// </summary>
public sealed record PayPalWebhookWorkItem(
    string ProviderEventKey,
    string EventType,
    string ProviderReference,
    string? TransactionReference,
    PaymentProviderStatus Status,
    long? AmountMinor,
    string? Currency)
{
    public const string ProviderEventKeyPrefix = "paypal:";
    // payment_provider_events.ProviderEventKey is varchar(255), including the prefix.
    public static readonly int MaxProviderEventKeyLength = 255 - ProviderEventKeyPrefix.Length;
}

/// <summary>
/// Xử lý webhook PayPal đã xác minh ở worker: điều phối capture/settlement hoặc mở manual review.
/// Idempotency nhiều lớp: inbox theo (consumer, outbox message id) do publisher giữ, unique
/// `payment_provider_events.provider_event_key` theo provider event, và settlement service tự
/// chống trùng theo trạng thái attempt khi ingress đã ghi provider event.
/// </summary>
public sealed class PayPalWebhookOutboxConsumer(
    IServiceScopeFactory scopes,
    ILogger<PayPalWebhookOutboxConsumer> logger) : IOutboxMessageConsumer
{
    public const string EventTypeName = "payment.paypal_webhook_received";
    public const string ConsumerNameValue = "payment:paypal-webhook";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public string EventType => EventTypeName;
    public string ConsumerName => ConsumerNameValue;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var work = Deserialize(message);
        var providerEventKey = PayPalWebhookWorkItem.ProviderEventKeyPrefix + work.ProviderEventKey;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var settlement = scope.ServiceProvider.GetRequiredService<IPaymentSettlementService>();
        var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();

        var attempt = await FindAttemptAsync(db, work, ct);
        if (attempt is null)
        {
            // Không có attempt nào để áp dụng: kết thúc được (không retry vô ích), nhưng phải
            // lưu lại event đã xác minh để vận hành đối soát được, không nuốt im lặng.
            await PersistUnmatchedAsync(db, work, providerEventKey, ct);
            logger.LogError(
                "Verified PayPal event {EventKey} ({EventType}) has no matching payment attempt for {ProviderReference}.",
                work.ProviderEventKey, work.EventType, work.ProviderReference);
            return;
        }

        var eventRow = await db.ProviderEvents.SingleOrDefaultAsync(
            x => x.ProviderEventKey == providerEventKey, ct);
        if (eventRow is not null)
        {
            eventRow.PaymentAttemptId = attempt.Id;
            await db.SaveChangesAsync(ct);
        }

        if (string.IsNullOrWhiteSpace(work.ProviderReference))
            work = work with { ProviderReference = attempt.ProviderReference };

        if (work.EventType == "PAYMENT.CAPTURE.COMPLETED")
        {
            await SettleCaptureAsync(db, settlement, attempt, work, ct);
            return;
        }

        if (work.EventType == "CHECKOUT.ORDER.APPROVED")
        {
            await HandleApprovedAsync(db, provider, settlement, attempt, work, ct);
            return;
        }

        var reviewType = ReviewType(work.EventType);
        if (reviewType is null)
        {
            logger.LogInformation(
                "Verified PayPal event {EventKey} ({EventType}) retained without a payment state change.",
                work.ProviderEventKey, work.EventType);
            return;
        }

        await PersistReviewAsync(db, attempt, work, providerEventKey, reviewType, ct);
    }

    private static PayPalWebhookWorkItem Deserialize(OutboxMessage message)
    {
        PayPalWebhookWorkItem? work;
        try
        {
            work = JsonSerializer.Deserialize<PayPalWebhookWorkItem>(message.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new OutboxPermanentException(
                $"Invalid payment.paypal_webhook_received payload for message {message.Id}.", ex);
        }

        if (work is null
            || string.IsNullOrWhiteSpace(work.ProviderEventKey)
            || work.ProviderEventKey.Length > PayPalWebhookWorkItem.MaxProviderEventKeyLength
            || string.IsNullOrWhiteSpace(work.EventType)
            || (string.IsNullOrWhiteSpace(work.ProviderReference)
                && (work.EventType == "CHECKOUT.ORDER.APPROVED"
                    || string.IsNullOrWhiteSpace(work.TransactionReference))))
            throw new OutboxPermanentException(
                $"payment.paypal_webhook_received message {message.Id} is incomplete.");
        return work;
    }

    private static async Task<PaymentAttempt?> FindAttemptAsync(
        PaymentDbContext db, PayPalWebhookWorkItem work, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(work.ProviderReference))
        {
            var byOrder = await db.PaymentAttempts.FirstOrDefaultAsync(
                x => x.Provider == "PayPal" && x.ProviderReference == work.ProviderReference, ct);
            if (byOrder is not null) return byOrder;
        }
        if (string.IsNullOrWhiteSpace(work.TransactionReference)) return null;
        return await db.PaymentAttempts.FirstOrDefaultAsync(
            x => x.Provider == "PayPal" && x.ProviderTransactionReference == work.TransactionReference, ct);
    }

    private async Task SettleCaptureAsync(
        PaymentDbContext db, IPaymentSettlementService settlement, PaymentAttempt attempt,
        PayPalWebhookWorkItem work, CancellationToken ct)
    {
        if (work.Status != PaymentProviderStatus.Succeeded)
            throw new OutboxPermanentException(
                $"PayPal capture event {work.ProviderEventKey} is not a successful capture.");

        // Không truyền providerEventKey: ingress đã ghi đủ PaymentProviderEvent với key
        // `paypal:{ProviderEventKey}` trước khi enqueue, và settlement tự dedup theo trạng thái
        // attempt (Paid/Refunded → AlreadyResolved) nên không cần reservation lặp.
        var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attempt.Id, work.ProviderReference, null, work.TransactionReference,
            work.AmountMinor, work.Currency, Source: "paypal_webhook", ProviderEventType: work.EventType,
            RecordedProviderEventKey: PayPalWebhookWorkItem.ProviderEventKeyPrefix + work.ProviderEventKey), ct);

        switch (result.Outcome)
        {
            case PaymentSettlementOutcome.Settled:
            case PaymentSettlementOutcome.Duplicate:
            case PaymentSettlementOutcome.AlreadyResolved:
            case PaymentSettlementOutcome.LateSuccessRefundPending:
                logger.LogInformation(
                    "PayPal capture event {EventKey} for order {OrderId} -> {Outcome}.",
                    work.ProviderEventKey, attempt.OrderId, result.Outcome);
                return;
            case PaymentSettlementOutcome.InventoryUnavailable:
                // Tiền đã về nhưng inventory chưa bán được: để worker retry có backoff thay vì
                // nuốt message; attempt vẫn Pending/Unknown cho tới lần sau hoặc reconciliation.
                throw new IOException(
                    $"Payment settlement could not sell inventory for order {attempt.OrderId}; retrying.");
            default:
                // AmountMismatch / ReferenceMismatch / CaptureUnverified: retry không thể tự
                // sửa — chuyển quarantine để vận hành xem, không đánh dấu đã xử lý xong.
                throw new OutboxPermanentException(
                    $"PayPal capture event {work.ProviderEventKey} rejected by settlement: {result.Outcome} ({result.Detail}).");
        }
    }

    /// <summary>
    /// `CHECKOUT.ORDER.APPROVED` KHÔNG phải bằng chứng đã capture. Worker gọi capture với
    /// provider request id ổn định (PayPal idempotent theo request id) rồi query xác nhận
    /// số tiền; chỉ khi query xác nhận Succeeded mới settlement. Outcome không xác định được
    /// đẩy sang reconciliation thay vì retry mù một capture khác.
    /// </summary>
    private async Task HandleApprovedAsync(
        PaymentDbContext db, IPaymentProvider provider, IPaymentSettlementService settlement,
        PaymentAttempt attempt, PayPalWebhookWorkItem work, CancellationToken ct)
    {
        if (attempt.Status == PaymentStatus.Paid)
        {
            logger.LogInformation(
                "PayPal approved event {EventKey}: attempt {AttemptId} already Paid.", work.ProviderEventKey, attempt.Id);
            return;
        }

        // Cancellation can prevent inbox acknowledgement after the handoff was saved.
        // Reconciliation owns that unknown capture; redelivery must not submit it again.
        if (attempt.Status == PaymentStatus.UnknownPendingReconciliation
            && attempt.ReconciliationNote?.StartsWith("approved_webhook_capture_", StringComparison.Ordinal) == true)
            return;

        PaymentProviderStatus captureStatus;
        try
        {
            var capture = await provider.CapturePaymentAsync(work.ProviderReference, ct);
            captureStatus = capture.Status;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex,
                "PayPal capture outcome unknown for approved attempt {AttemptId}; handing to reconciliation.", attempt.Id);
            await ParkForReconciliationAsync(db, attempt.Id, "approved_webhook_capture_outcome_unknown");
            return;
        }

        if (captureStatus != PaymentProviderStatus.Succeeded)
        {
            // Capture pending/not completed: query xác nhận trạng thái thật thay vì đoán.
            if (!await TryQueryAndSettleAsync(db, provider, settlement, attempt, work, ct))
                logger.LogInformation(
                    "PayPal approved event {EventKey}: capture not settled for attempt {AttemptId}.",
                    work.ProviderEventKey, attempt.Id);
            return;
        }

        if (!await TryQueryAndSettleAsync(db, provider, settlement, attempt, work, ct))
            await ParkForReconciliationAsync(db, attempt.Id, "approved_webhook_capture_query_pending");
    }

    private async Task<bool> TryQueryAndSettleAsync(
        PaymentDbContext db, IPaymentProvider provider, IPaymentSettlementService settlement,
        PaymentAttempt attempt, PayPalWebhookWorkItem work, CancellationToken ct)
    {
        PaymentProviderQueryResult query;
        try
        {
            query = await provider.QueryPaymentAsync(work.ProviderReference, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex,
                "PayPal query failed after capture for approved attempt {AttemptId}; handing to reconciliation.", attempt.Id);
            await ParkForReconciliationAsync(db, attempt.Id, "approved_webhook_capture_query_unknown");
            return true;   // đã xử lý xong (đẩy sang reconciliation), không retry capture lần nữa
        }

        if (!string.Equals(query.ProviderReference, work.ProviderReference, StringComparison.Ordinal))
            throw new OutboxPermanentException(
                $"PayPal query reference mismatch for approved event {work.ProviderEventKey}.");

        if (query.Status != PaymentProviderStatus.Succeeded)
            return false;

        var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attempt.Id, query.ProviderReference, null, query.TransactionReference,
            query.AmountMinor, query.Currency, Source: "paypal_approved_webhook_capture",
            RecordedProviderEventKey: PayPalWebhookWorkItem.ProviderEventKeyPrefix + work.ProviderEventKey), ct);

        if (result.Outcome == PaymentSettlementOutcome.InventoryUnavailable)
            throw new IOException($"Inventory unavailable for approved order {attempt.OrderId}; retrying.");
        if (result.Outcome is PaymentSettlementOutcome.AmountMismatch
            or PaymentSettlementOutcome.ReferenceMismatch or PaymentSettlementOutcome.CaptureUnverified)
            throw new OutboxPermanentException(
                $"PayPal approved event {work.ProviderEventKey} rejected by settlement: {result.Outcome}.");
        logger.LogInformation(
            "PayPal approved event {EventKey} settled capture for order {OrderId} -> {Outcome}.",
            work.ProviderEventKey, attempt.OrderId, result.Outcome);
        return true;
    }

    private static async Task ParkForReconciliationAsync(
        PaymentDbContext db, Guid attemptId, string note)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = cleanup.Token;
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null || attempt.Status != PaymentStatus.Pending) return;
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        attempt.ReconciliationNote = note;
        attempt.NextReconciliationAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { /* Verified event khác đã hoàn tất attempt này. */ }
    }

    private static string? ReviewType(string eventType) => eventType switch
    {
        "PAYMENT.CAPTURE.DENIED" => PaymentExceptionTypes.PaymentRequiresManualReview,
        "PAYMENT.CAPTURE.REVERSED" or "PAYMENT.CAPTURE.REFUNDED"
            or "CHECKOUT.PAYMENT-APPROVAL.REVERSED" => PaymentExceptionTypes.ProviderReversedOrRefundedExternally,
        "CUSTOMER.DISPUTE.CREATED" or "CUSTOMER.DISPUTE.UPDATED"
            or "CUSTOMER.DISPUTE.RESOLVED" => PaymentExceptionTypes.ProviderDispute,
        _ => null
    };

    private static async Task PersistUnmatchedAsync(
        PaymentDbContext db, PayPalWebhookWorkItem work, string providerEventKey, CancellationToken ct)
    {
        if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == providerEventKey, ct)) return;
        db.ProviderEvents.Add(new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = providerEventKey,
            ProviderReference = work.ProviderReference, EventType = work.EventType,
            ResponseJson = JsonSerializer.Serialize(new
            {
                eventType = work.EventType, providerReference = work.ProviderReference,
                transactionReference = work.TransactionReference, amountMinor = work.AmountMinor,
                currency = work.Currency, status = work.Status.ToString(), unmatched = true
            }),
            CreatedAt = DateTime.UtcNow
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == providerEventKey, ct)) return;
            throw;
        }
    }

    private static async Task PersistReviewAsync(
        PaymentDbContext db, PaymentAttempt attempt, PayPalWebhookWorkItem work,
        string providerEventKey, string reviewType, CancellationToken ct)
    {
        var exception = await db.PaymentExceptions.FirstOrDefaultAsync(
            x => x.PaymentAttemptId == attempt.Id && x.Type == reviewType, ct);
        if (exception is null)
        {
            exception = new PaymentException
            {
                Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = reviewType,
                Provider = "PayPal", ProviderReference = work.ProviderReference,
                AmountMinor = attempt.AmountMinor, Status = PaymentExceptionStatus.Pending,
                CreatedAt = DateTime.UtcNow
            };
            db.PaymentExceptions.Add(exception);
        }
        exception.ProviderEventKey = providerEventKey;
        exception.ActualAmountMinor = work.AmountMinor;
        exception.ActualCurrency = work.Currency;
        exception.Reason = $"provider_event:{work.EventType}";
        exception.RequiresManualReview = true;
        exception.ReconciliationNote = "provider_event_requires_operator_review";
        attempt.RequiresManualReview = true;

        var eventRow = await db.ProviderEvents.FirstOrDefaultAsync(
            x => x.ProviderEventKey == providerEventKey, ct);
        if (eventRow is null)
        {
            eventRow = new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = providerEventKey,
                ProviderReference = work.ProviderReference, EventType = work.EventType,
                PaymentAttemptId = attempt.Id,
                ResponseJson = JsonSerializer.Serialize(new
                {
                    eventType = work.EventType, providerReference = work.ProviderReference,
                    transactionReference = work.TransactionReference, amountMinor = work.AmountMinor,
                    currency = work.Currency, status = work.Status.ToString()
                }),
                CreatedAt = DateTime.UtcNow
            };
            db.ProviderEvents.Add(eventRow);
        }
        else
        {
            // Ingress đã ghi dấu event; bổ sung attempt và kết quả xử lý ở worker.
            eventRow.PaymentAttemptId = attempt.Id;
            eventRow.ResponseJson = JsonSerializer.Serialize(new
            {
                eventType = work.EventType, providerReference = work.ProviderReference,
                transactionReference = work.TransactionReference, amountMinor = work.AmountMinor,
                currency = work.Currency, status = work.Status.ToString(), manualReview = true
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
