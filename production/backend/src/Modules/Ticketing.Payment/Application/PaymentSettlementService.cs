using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Application;

public enum PaymentSettlementOutcome
{
    /// <summary>Verified success applied: Paid + inventory sold + `payment.confirmed` outbox.</summary>
    Settled,

    /// <summary>Verified success but the order is no longer payable: parked for refund, no ticket/inventory sold.</summary>
    LateSuccessRefundPending,

    /// <summary>Same provider event already processed (idempotent ACK, no double state change/outbox).</summary>
    Duplicate,

    /// <summary>Attempt/refund already resolved by an earlier verified transition.</summary>
    AlreadyResolved,

    /// <summary>
    /// Provider-reported money does not match the attempt.
    /// </summary>
    AmountMismatch,

    /// <summary>Provider không báo amount/currency nên KHÔNG xác minh được tiền → không được settle.</summary>
    MoneyUnverified,

    /// <summary>Success của PayPal thiếu capture reference nên không thể refund/đối soát → không settle.</summary>
    CaptureUnverified,

    /// <summary>Provider reference does not match the attempt.</summary>
    ReferenceMismatch,

    /// <summary>Inventory rows are no longer owned by the hold; attempt stays Pending for retry/operator.</summary>
    InventoryUnavailable,

    /// <summary>Refund cannot be applied because the attempt is not in a refundable state.</summary>
    NotRefundable,

    /// <summary>Provider confirmed that no payment was captured, so the attempt was safely expired.</summary>
    PaymentNotCaptured,

    NotFound
}

public sealed record PaymentSettlementResult(
    PaymentSettlementOutcome Outcome,
    Guid? AttemptId = null,
    Guid? ExceptionId = null,
    string? Detail = null)
{
    /// <summary>True only when this call actually changed financial state (so exactly one outbox message).</summary>
    public bool StateChanged =>
        Outcome is PaymentSettlementOutcome.Settled or PaymentSettlementOutcome.LateSuccessRefundPending
            or PaymentSettlementOutcome.PaymentNotCaptured;
}

/// <summary>
/// Kết quả provider ĐÃ ĐƯỢC XÁC MINH server-server (verified webhook signature, hoặc provider query).
/// <paramref name="ProviderEventKey"/> là khóa dedup cuối cùng (đã namespace theo provider) cho
/// webhook; null khi transition được dẫn xuất từ provider query (không có provider event row).
/// </summary>
public sealed record VerifiedPaymentSuccess(
    Guid AttemptId,
    string ProviderReference,
    string? ProviderEventKey,
    string? ProviderTransactionReference,
    long? AmountMinor,
    string? Currency,
    string Source,
    string? ProviderEventType = null);

public interface IPaymentSettlementService
{
    /// <summary>
    /// Áp transition "thanh toán thành công đã xác minh" theo đúng invariant của webhook:
    /// khóa attempt/order/hold, recheck trạng thái, verify reference + amount/currency,
    /// rồi hoặc Paid+MarkSold+outbox `payment.confirmed`, hoặc late success
    /// (UnknownPendingReconciliation + exception, KHÔNG MarkSold).
    /// </summary>
    Task<PaymentSettlementResult> ApplyVerifiedPaymentSuccessAsync(
        VerifiedPaymentSuccess success, CancellationToken ct);

    /// <summary>Resolve a payment manual-review item only after the provider confirms no capture.</summary>
    Task<PaymentSettlementResult> ApplyVerifiedPaymentFailureAsync(
        Guid manualReviewExceptionId, string providerReference, string source, CancellationToken ct);

    /// <summary>
    /// Áp transition "refund đã xác minh" cho exception Pending. Tiền hoàn và reference do provider
    /// báo là tham số BẮT BUỘC: transition tự verify reference (non-empty, không mâu thuẫn với bản ghi cũ)
    /// và money (amount/currency khớp attempt + exception) trước khi đánh Refunded.
    /// </summary>
    Task<PaymentSettlementResult> ApplyVerifiedRefundAsync(
        Guid refundExceptionId, string providerRefundReference, long amountMinor, string currency,
        string source, CancellationToken ct);
}

/// <summary>
/// Nguồn DUY NHẤT của state transition Paid/Refunded và hết hạn đã xác minh cho Payment:
/// webhook, admin review/refund và reconciliation worker đều đi qua đây để giữ invariant.
/// UoW là scoped và dùng một lần: mỗi lần gọi mở đúng một transaction (Begin → Commit/Rollback).
/// </summary>
public sealed class PaymentSettlementService(
    PaymentDbContext db,
    BookingDbContext booking,
    InventoryDbContext inventoryDb,
    IInventoryReservationService inventory,
    IOutboxRepository outbox,
    ICrossModuleUnitOfWork uow,
    ILogger<PaymentSettlementService> logger,
    IShowAccessibilityChecker showAccessibility) : IPaymentSettlementService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string MoneyUnverifiedPrefix = "money_unverified";

    public async Task<PaymentSettlementResult> ApplyVerifiedPaymentSuccessAsync(
        VerifiedPaymentSuccess success, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(db);
        uow.Enlist(booking);
        uow.Enlist(inventoryDb);

        await LockAsync(uow, """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", success.AttemptId, ct);
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == success.AttemptId, ct);
        if (attempt is null)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotFound, success.AttemptId, Detail: "attempt_not_found");
        }

        // Caller (endpoint) có thể đã track attempt này với giá trị cũ; sau khi giữ row lock phải đọc lại
        // từ DB để mọi quyết định dựa trên trạng thái mới nhất, không dựa trên snapshot cũ trong memory.
        await db.Entry(attempt).ReloadAsync(ct);

        if (!string.Equals(attempt.ProviderReference, success.ProviderReference, StringComparison.Ordinal))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.ReferenceMismatch, attempt.Id,
                Detail: "provider_reference_mismatch");
        }

        // Reserve the provider event inside this transaction before any state change: a concurrent
        // duplicate blocks on the unique index and can never mutate business state twice.
        PaymentProviderEvent? providerEvent = null;
        if (!string.IsNullOrWhiteSpace(success.ProviderEventKey))
        {
            providerEvent = new PaymentProviderEvent
            {
                Id = Guid.NewGuid(),
                ProviderEventKey = success.ProviderEventKey!,
                ProviderReference = attempt.ProviderReference,
                EventType = success.ProviderEventType,
                PaymentAttemptId = attempt.Id,
                CreatedAt = dbNow
            };
            db.ProviderEvents.Add(providerEvent);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                await uow.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return new PaymentSettlementResult(PaymentSettlementOutcome.Duplicate, success.AttemptId,
                    Detail: "duplicate_provider_event");
            }
        }

        var moneyProblem = VerifyMoney(attempt, success.AmountMinor, success.Currency);
        if (moneyProblem is not null)
        {
            var outcome = moneyProblem.StartsWith(MoneyUnverifiedPrefix, StringComparison.Ordinal)
                ? PaymentSettlementOutcome.MoneyUnverified
                : PaymentSettlementOutcome.AmountMismatch;
            return await RejectAsync(providerEvent, attempt, success, outcome, moneyProblem, dbNow, ct);
        }

        // PayPal success PHẢI có capture reference: không có capture id thì không thể refund/đối soát
        // về sau, nên không được đánh Paid và cũng không được coi là đã xác minh.
        var captureReference = success.ProviderTransactionReference ?? attempt.ProviderTransactionReference;
        if (IsPayPal(attempt) && string.IsNullOrWhiteSpace(captureReference))
        {
            return await RejectAsync(providerEvent, attempt, success, PaymentSettlementOutcome.CaptureUnverified,
                "capture_reference_missing", dbNow, ct);
        }

        // Recheck sau khi khóa: attempt đã ở trạng thái tài chính cuối thì chỉ ACK,
        // không đổi state, không phát outbox lần hai.
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded)
        {
            await ResolveManualReviewArtifactsAsync(attempt.Id, dbNow, ct);
            attempt.RequiresManualReview = await db.PaymentExceptions.AnyAsync(x =>
                x.PaymentAttemptId == attempt.Id && x.Status == PaymentExceptionStatus.Pending
                    && x.Type != PaymentExceptionTypes.PaymentRequiresManualReview
                    && x.Type != PaymentExceptionTypes.AmountMismatch
                    && x.RequiresManualReview, ct);
            attempt.NextReconciliationAt = null;
            if (!attempt.RequiresManualReview)
                attempt.ReconciliationNote = null;
            attempt.LastReconciledAt = dbNow;
            return await AcknowledgeAsync(providerEvent, attempt, PaymentSettlementOutcome.AlreadyResolved,
                attempt.Status.ToString(), ct, persistWithoutProviderEvent: true);
        }

        // Chỉ LateSuccess/Refund đang chờ mới chặn settle: hai loại này đã giữ khoản tiền đó cho một
        // quy trình khác. Discrepancy cần người xem (PaymentRequiresManualReview) KHÔNG chặn — nếu không,
        // attempt Unknown quá hạn sẽ bị ACK mãi và không bao giờ được settle/đưa vào hàng chờ refund.
        if (await db.PaymentExceptions.AnyAsync(
                x => x.PaymentAttemptId == attempt.Id
                    && x.Status == PaymentExceptionStatus.Pending
                    && (x.Type == PaymentExceptionTypes.LateSuccessRefundPending
                        || x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation), ct))
            return await AcknowledgeAsync(providerEvent, attempt, PaymentSettlementOutcome.AlreadyResolved,
                "open_refund_or_late_success_exception", ct);

        attempt.ProviderTransactionReference = captureReference;

        await LockAsync(uow, """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""", attempt.OrderId, ct);
        var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId, ct);
        if (attempt.AmountMinor != order.BuyerTotalMinor
            || !string.Equals(attempt.Currency, order.Currency, StringComparison.OrdinalIgnoreCase))
            return await RejectAsync(providerEvent, attempt, success, PaymentSettlementOutcome.AmountMismatch,
                "payment_attempt_order_snapshot_mismatch", dbNow, ct);

        // Suất có thể bị hủy trong lúc khách đang thanh toán. Tiền đã về nhưng hàng
        // không còn bán được thì đi đúng nhánh late-success: không MarkSold, không
        // Paid, chuyển hàng chờ refund — cùng cách xử lý order hết hạn.
        var showIsSellable = await showAccessibility.IsSubscribableAsync(
            await booking.Holds.AsNoTracking()
                .Where(h => h.Id == order.HoldId)
                .Select(h => h.ShowId)
                .SingleAsync(ct),
            ct);

        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= dbNow || !showIsSellable)
        {
            return await ParkLateSuccessAsync(attempt, order, providerEvent, success, success.Source, dbNow, ct);
        }

        await LockAsync(uow, """SELECT "Id" FROM "holds" WHERE "Id" = @id FOR UPDATE""", order.HoldId, ct);
        var hold = await booking.Holds.Include(x => x.Items).SingleAsync(x => x.Id == order.HoldId, ct);
        if (hold.ActorId != order.ActorId)
        {
            return await ParkLateSuccessAsync(attempt, order, providerEvent, success,
                "hold_actor_mismatch", dbNow, ct);
        }

        var seatIds = hold.Items.Where(x => x.InventoryUnitId.HasValue).Select(x => x.InventoryUnitId!.Value).ToArray();
        var buckets = hold.Items.Where(x => x.BucketId.HasValue).GroupBy(x => x.BucketId!.Value)
            .ToDictionary(x => x.Key, x => x.Sum(i => i.Quantity));

        var transaction = booking.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Payment settlement transaction was not enlisted in Booking.");
        await transaction.CreateSavepointAsync("before_inventory_sale", ct);
        try
        {
            // Kết quả thực tế của MarkSold được kiểm tra: service này throw khi hold không còn
            // sở hữu đủ inventory, và lỗi đó rollback toàn bộ transaction (không bán một phần).
            await inventory.MarkSoldAsync(hold.Id, dbNow, seatIds, buckets, ct);
        }
        catch (InvalidOperationException ex)
        {
            // Ownership can be lost if expiry released the hold just before settlement.
            // Roll back only the inventory attempt, then commit this verified payment as
            // late-success/refund-pending instead of discarding the provider confirmation.
            await transaction.RollbackToSavepointAsync("before_inventory_sale", ct);
            inventoryDb.ChangeTracker.Clear();
            logger.LogWarning(ex,
                "Verified payment for order {OrderId} arrived after inventory ownership was lost; parking for refund.",
                order.Id);
            return await ParkLateSuccessAsync(attempt, order, providerEvent, success,
                "inventory_ownership_lost", dbNow, ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or NpgsqlException)
        {
            await uow.RollbackAsync(ct);
            if (PostgresTransactionRetry.IsRetryable(ex))
                throw;

            logger.LogError(ex,
                "Inventory sell failed for order {OrderId}; attempt {AttemptId} stays Pending for retry/manual review",
                order.Id, attempt.Id);
            return new PaymentSettlementResult(PaymentSettlementOutcome.InventoryUnavailable, attempt.Id,
                Detail: "inventory_not_owned");
        }
        await transaction.ReleaseSavepointAsync("before_inventory_sale", ct);

        hold.Status = HoldStatus.Converted;
        order.Status = OrderStatus.Paid;
        order.PaidAt = dbNow;
        attempt.Status = PaymentStatus.Paid;
        attempt.PaidAt = dbNow;
        attempt.NextReconciliationAt = null;
        attempt.RequiresManualReview = false;
        attempt.ReconciliationNote = null;
        attempt.LastReconciledAt = dbNow;
        // Attempt đã Paid một cách xác minh: discrepancy cũ (nếu có) không còn là việc của người xử lý.
        await ResolveManualReviewArtifactsAsync(attempt.Id, dbNow, ct);
        await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
            new { attemptId = attempt.Id, orderId = order.Id }, uow.Connection!, uow.Transaction, ct);

        await booking.SaveChangesAsync(ct);
        if (providerEvent is not null)
            providerEvent.ResponseJson = JsonSerializer.Serialize(new { status = "processed" }, Json);
        await db.SaveChangesAsync(ct);
        await uow.CommitAsync(ct);
        logger.LogInformation("Payment settled Paid: attempt {AttemptId} order {OrderId} source {Source}",
            attempt.Id, order.Id, success.Source);
        return new PaymentSettlementResult(PaymentSettlementOutcome.Settled, attempt.Id, Detail: success.Source);
    }

    public async Task<PaymentSettlementResult> ApplyVerifiedPaymentFailureAsync(
        Guid manualReviewExceptionId, string providerReference, string source, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(db);

        var attemptId = await db.PaymentExceptions.AsNoTracking()
            .Where(x => x.Id == manualReviewExceptionId)
            .Select(x => (Guid?)x.PaymentAttemptId)
            .SingleOrDefaultAsync(ct);
        if (attemptId is not Guid id)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotFound,
                ExceptionId: manualReviewExceptionId, Detail: "manual_review_exception_not_found");
        }

        await LockAsync(uow, """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", id, ct);
        await LockAsync(uow, """SELECT "Id" FROM "payment_exceptions" WHERE "Id" = @id FOR UPDATE""",
            manualReviewExceptionId, ct);
        var attempt = await db.PaymentAttempts.SingleAsync(x => x.Id == id, ct);
        await db.Entry(attempt).ReloadAsync(ct);
        var exception = await db.PaymentExceptions.SingleAsync(x => x.Id == manualReviewExceptionId, ct);
        await db.Entry(exception).ReloadAsync(ct);

        if (!string.Equals(attempt.ProviderReference, providerReference, StringComparison.Ordinal)
            || !string.Equals(exception.ProviderReference, providerReference, StringComparison.Ordinal))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.ReferenceMismatch, id,
                manualReviewExceptionId, "provider_reference_mismatch");
        }
        if (exception.Type != PaymentExceptionTypes.PaymentRequiresManualReview
            || exception.Status != PaymentExceptionStatus.Pending)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotRefundable, id,
                manualReviewExceptionId, "manual_review_exception_changed");
        }
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.AlreadyResolved, id,
                manualReviewExceptionId, attempt.Status.ToString());
        }

        // Never let a provider failure overwrite an already recorded amount mismatch or refund flow.
        if (await db.PaymentExceptions.AnyAsync(x => x.PaymentAttemptId == id
                && x.Status == PaymentExceptionStatus.Pending
                && x.Type != PaymentExceptionTypes.PaymentRequiresManualReview, ct))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotRefundable, id,
                manualReviewExceptionId, "another_payment_exception_is_pending");
        }

        attempt.Status = PaymentStatus.Expired;
        attempt.NextReconciliationAt = null;
        attempt.RequiresManualReview = false;
        attempt.ReconciliationNote = "provider_reports_no_capture_confirmed";
        attempt.LastReconciledAt = dbNow;
        var manualReviews = await db.PaymentExceptions.Where(x => x.PaymentAttemptId == id
                && x.Type == PaymentExceptionTypes.PaymentRequiresManualReview
                && x.Status == PaymentExceptionStatus.Pending)
            .ToListAsync(ct);
        foreach (var item in manualReviews)
        {
            item.Status = PaymentExceptionStatus.Resolved;
            item.RequiresManualReview = false;
            item.NextReconciliationAt = null;
            item.LastReconciledAt = dbNow;
        }

        await db.SaveChangesAsync(ct);
        await uow.CommitAsync(ct);
        logger.LogInformation("Provider confirmed no payment capture for attempt {AttemptId} source {Source}.",
            id, source);
        return new PaymentSettlementResult(PaymentSettlementOutcome.PaymentNotCaptured, id,
            manualReviewExceptionId, "provider_confirmed_no_capture");
    }

    public async Task<PaymentSettlementResult> ApplyVerifiedRefundAsync(
        Guid refundExceptionId, string providerRefundReference, long amountMinor, string currency,
        string source, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(db);
        uow.Enlist(booking);

        // Đọc attempt id trước khi lock (không giữ lock nào), rồi lock theo đúng thứ tự của nhánh
        // payment: attempt -> exception. Ngược thứ tự sẽ tạo chu kỳ chờ chéo với webhook/reconciliation.
        var refundAttemptId = await db.PaymentExceptions.AsNoTracking()
            .Where(x => x.Id == refundExceptionId)
            .Select(x => (Guid?)x.PaymentAttemptId)
            .SingleOrDefaultAsync(ct);
        if (refundAttemptId is not Guid attemptId)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotFound, ExceptionId: refundExceptionId,
                Detail: "refund_exception_not_found");
        }

        await LockAsync(uow, """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", attemptId, ct);
        await LockAsync(uow, """SELECT "Id" FROM "payment_exceptions" WHERE "Id" = @id FOR UPDATE""", refundExceptionId, ct);

        // Reload trong transaction đang giữ lock: caller/endpoint có thể đã track row với giá trị cũ.
        var attempt = await db.PaymentAttempts.SingleAsync(x => x.Id == attemptId, ct);
        await db.Entry(attempt).ReloadAsync(ct);
        var exception = await db.PaymentExceptions.SingleAsync(x => x.Id == refundExceptionId, ct);
        await db.Entry(exception).ReloadAsync(ct);

        if (exception.Status is PaymentExceptionStatus.Refunded or PaymentExceptionStatus.Resolved
            || attempt.Status == PaymentStatus.Refunded)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.AlreadyResolved, attempt.Id, exception.Id,
                Detail: "refund_already_applied");
        }

        if (attempt.Status is not (PaymentStatus.Paid or PaymentStatus.UnknownPendingReconciliation))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotRefundable, attempt.Id, exception.Id,
                Detail: attempt.Status.ToString());
        }

        // Reference do provider báo là bắt buộc và phải dùng được làm khóa tra cứu refund.
        if (string.IsNullOrWhiteSpace(providerRefundReference) || providerRefundReference.Length > 100)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.ReferenceMismatch, attempt.Id, exception.Id,
                Detail: string.IsNullOrWhiteSpace(providerRefundReference)
                    ? "provider_refund_reference_missing"
                    : "provider_refund_reference_too_long");
        }

        var moneyProblem = VerifyRefundMoney(attempt, exception, amountMinor, currency);
        if (moneyProblem is not null)
        {
            await uow.RollbackAsync(ct);
            logger.LogWarning("Rejected verified refund for exception {ExceptionId}: {Detail}",
                exception.Id, moneyProblem);
            return new PaymentSettlementResult(PaymentSettlementOutcome.AmountMismatch, attempt.Id, exception.Id,
                Detail: moneyProblem);
        }

        if (exception.Type != PaymentExceptionTypes.RefundPendingProviderConfirmation
            || exception.ProviderReference != attempt.ProviderReference
            || (exception.ProviderRefundReference is not null && exception.ProviderRefundReference != providerRefundReference))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.ReferenceMismatch, attempt.Id, exception.Id,
                Detail: "refund_reference_mismatch");
        }

        await LockAsync(uow, """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""", attempt.OrderId, ct);
        var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId, ct);
        await booking.Entry(order).ReloadAsync(ct);
        if (order.PayoutStatus == PayoutStatus.PayoutConfirmed)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotRefundable, attempt.Id, exception.Id,
                Detail: "payout_confirmed_refund_blocked");
        }

        var anotherPaidAttemptRemains = await db.PaymentAttempts.AnyAsync(
            x => x.OrderId == attempt.OrderId && x.Id != attempt.Id && x.Status == PaymentStatus.Paid, ct);
        if (!anotherPaidAttemptRemains && amountMinor != order.BuyerTotalMinor)
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.AmountMismatch, attempt.Id, exception.Id,
                Detail: "refund_amount_does_not_match_order_buyer_total");
        }

        var refundReason = exception.RefundReason ?? attempt.RefundReason;
        var refundFeeRules = order.RefundFeeRulesJson is null
            ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, bool>(
                JsonSerializer.Deserialize<Dictionary<string, bool>>(order.RefundFeeRulesJson) ?? [],
                StringComparer.OrdinalIgnoreCase);
        if (!anotherPaidAttemptRemains && order.PlatformFeeMinor > 0
            && (refundReason is null || !refundFeeRules.ContainsKey(refundReason.Value.ToString())))
        {
            await uow.RollbackAsync(ct);
            return new PaymentSettlementResult(PaymentSettlementOutcome.NotRefundable, attempt.Id, exception.Id,
                Detail: "fee_refund_rule_missing_from_order_snapshot");
        }

        exception.ProviderRefundReference = providerRefundReference;
        attempt.Status = PaymentStatus.Refunded;
        attempt.RefundReason = refundReason;
        attempt.RefundedAt ??= dbNow;
        attempt.NextReconciliationAt = null;
        attempt.RequiresManualReview = false;
        attempt.ReconciliationNote = null;
        attempt.LastReconciledAt = dbNow;

        // Mọi exception Pending của cùng attempt (late-success + refund + discrepancy) đã xử lý xong về mặt tiền.
        var pending = await db.PaymentExceptions
            .Where(x => x.PaymentAttemptId == attempt.Id && x.Status == PaymentExceptionStatus.Pending)
            .ToListAsync(ct);
        foreach (var item in pending)
        {
            item.Status = PaymentExceptionStatus.Refunded;
            item.RequiresManualReview = false;
            item.NextReconciliationAt = null;
            item.ReconciliationNote = null;
            item.LastReconciledAt = dbNow;
        }

        // A late success can be the duplicate payment for an order that already has a
        // different Paid attempt. Refund only this attempt's capture and keep the order
        // Paid while the original capture remains settled.
        order.Status = anotherPaidAttemptRemains ? OrderStatus.Paid : OrderStatus.Refunded;
        if (!anotherPaidAttemptRemains && order.PayoutStatus is not null)
        {
            order.PlatformFeeRefundedMinor = refundReason is { } reason
                && refundFeeRules.GetValueOrDefault(reason.ToString())
                ? order.PlatformFeeMinor
                : 0;
            order.OrganizerPayableMinor = checked(order.TicketSubtotalMinor
                - (order.PlatformFeeMinor - order.PlatformFeeRefundedMinor)
                - amountMinor);
            order.PayoutStatus = PayoutStatus.Calculated;
            order.PayoutReconciledAt = null;
            order.PayoutReconciledBy = null;
            order.PayoutScheduledAt = null;
            order.PayoutScheduledBy = null;
            order.PayoutReference = null;
            order.PayoutConfirmedAt = null;
            order.PayoutConfirmedBy = null;
        }

        await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.refunded",
            new
            {
                exceptionId = exception.Id,
                attemptId = attempt.Id,
                orderId = attempt.OrderId,
                amountMinor,
                currency,
                providerRefundReference,
                orderRemainsPaid = anotherPaidAttemptRemains
            },
            uow.Connection!, uow.Transaction, ct);
        // Refund does not reopen inventory; that is the current platform policy (ADR-booking-inventory-consistency.md).
        await booking.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        await uow.CommitAsync(ct);
        logger.LogInformation("Payment refund settled Refunded: attempt {AttemptId} order {OrderId} source {Source}",
            attempt.Id, attempt.OrderId, source);
        return new PaymentSettlementResult(PaymentSettlementOutcome.Settled, attempt.Id, exception.Id, Detail: source);
    }

    /// <summary>
    /// Money của refund PHẢI khớp cả attempt (số tiền đã capture) và exception (số tiền logical refund),
    /// và phải là số dương. Không xác minh được thì không được đánh Refunded.
    /// </summary>
    private static string? VerifyRefundMoney(
        PaymentAttempt attempt, PaymentException exception, long amountMinor, string currency)
    {
        if (amountMinor <= 0) return $"{MoneyUnverifiedPrefix}:provider_refund_amount_not_positive";
        if (string.IsNullOrWhiteSpace(currency)) return $"{MoneyUnverifiedPrefix}:provider_refund_currency_missing";
        if (amountMinor != attempt.AmountMinor || amountMinor != exception.AmountMinor)
            return $"refund_amount_mismatch expected={attempt.AmountMinor} provider={amountMinor}";
        if (!string.Equals(currency, attempt.Currency, StringComparison.OrdinalIgnoreCase))
            return $"refund_currency_mismatch expected={attempt.Currency} provider={currency}";
        return null;
    }

    /// <summary>
    /// Tiền do provider báo PHẢI khớp attempt trước khi đổi trạng thái tài chính.
    /// Provider không báo amount/currency (null) nghĩa là chưa xác minh được tiền → không settle.
    /// Trả null khi hợp lệ, ngược lại trả lý do (không chứa secret).
    /// </summary>
    private static string? VerifyMoney(PaymentAttempt attempt, long? amountMinor, string? currency)
    {
        if (amountMinor is not long amount) return $"{MoneyUnverifiedPrefix}:provider_amount_missing";
        if (string.IsNullOrWhiteSpace(currency)) return $"{MoneyUnverifiedPrefix}:provider_currency_missing";
        if (amount != attempt.AmountMinor)
            return $"amount_mismatch expected={attempt.AmountMinor} provider={amount}";
        if (!string.Equals(currency, attempt.Currency, StringComparison.OrdinalIgnoreCase))
            return $"currency_mismatch expected={attempt.Currency} provider={currency}";
        return null;
    }

    /// <summary>ACK idempotent: ghi dấu provider event rồi commit, hoặc rollback khi không có event.</summary>
    private async Task<PaymentSettlementResult> AcknowledgeAsync(
        PaymentProviderEvent? providerEvent, PaymentAttempt attempt,
        PaymentSettlementOutcome outcome, string detail, CancellationToken ct,
        bool persistWithoutProviderEvent = false)
    {
        if (providerEvent is not null || persistWithoutProviderEvent)
        {
            if (providerEvent is not null)
                providerEvent.ResponseJson = JsonSerializer.Serialize(new { status = "acknowledged" }, Json);
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
        }
        else
        {
            await uow.RollbackAsync(ct);
        }

        return new PaymentSettlementResult(outcome, attempt.Id, Detail: detail);
    }

    /// <summary>
    /// Từ chối transition (money/reference/capture chưa xác minh được): KHÔNG đổi state.
    /// Provider event đã verify chữ ký vẫn được ghi dấu để không mất dấu vết và để dedup lần sau.
    /// </summary>
    private async Task<PaymentSettlementResult> RejectAsync(
        PaymentProviderEvent? providerEvent, PaymentAttempt attempt, VerifiedPaymentSuccess success,
        PaymentSettlementOutcome outcome, string detail, DateTime dbNow, CancellationToken ct)
    {
        if (outcome == PaymentSettlementOutcome.AmountMismatch)
        {
            attempt.RequiresManualReview = true;
            attempt.NextReconciliationAt = null;
            attempt.ReconciliationNote = detail.Length <= 500 ? detail : detail[..500];

            var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x =>
                x.PaymentAttemptId == attempt.Id && x.Type == PaymentExceptionTypes.AmountMismatch, ct);
            if (exception is null)
            {
                exception = new PaymentException
                {
                    Id = Guid.NewGuid(),
                    PaymentAttemptId = attempt.Id,
                    Type = PaymentExceptionTypes.AmountMismatch,
                    AmountMinor = attempt.AmountMinor,
                    ProviderReference = attempt.ProviderReference,
                    Status = PaymentExceptionStatus.Pending,
                    CreatedAt = dbNow
                };
                db.PaymentExceptions.Add(exception);
            }

            exception.ActualAmountMinor = success.AmountMinor;
            exception.ActualCurrency = success.Currency;
            exception.Provider = attempt.Provider;
            exception.ProviderEventKey = success.ProviderEventKey;
            exception.CreatedBy = success.Source;
            exception.Reason = detail.Length <= 1000 ? detail : detail[..1000];
            if (exception.Status != PaymentExceptionStatus.Pending)
                exception.CreatedAt = dbNow;
            exception.Status = PaymentExceptionStatus.Pending;
            exception.RequiresManualReview = true;
            exception.ManualReviewAcknowledgedAt = null;
            exception.ManualReviewAcknowledgedBy = null;
            exception.ReconciliationNote = "verified_provider_money_mismatch";
        }

        if (providerEvent is not null)
        {
            providerEvent.ResponseJson = JsonSerializer.Serialize(new
            {
                status = outcome.ToString(),
                amountMinor = success.AmountMinor,
                currency = success.Currency
            }, Json);
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
        }
        else if (outcome == PaymentSettlementOutcome.AmountMismatch)
        {
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
        }
        else
        {
            await uow.RollbackAsync(ct);
        }

        logger.LogWarning("Rejected verified payment success for attempt {AttemptId}: {Detail}",
            attempt.Id, detail);
        return new PaymentSettlementResult(outcome, attempt.Id, Detail: detail);
    }

    private static bool IsPayPal(PaymentAttempt attempt) =>
        string.Equals(attempt.Provider, "PayPal", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Discrepancy đã hết cần người xử lý khi transition đã xác minh thắng: đánh Resolved để không còn
    /// nằm trong hàng chờ nhưng vẫn giữ nguyên dấu vết (không xoá row).
    /// </summary>
    private async Task ResolveManualReviewArtifactsAsync(Guid attemptId, DateTime dbNow, CancellationToken ct)
    {
        var stale = await db.PaymentExceptions
            .Where(x => x.PaymentAttemptId == attemptId
                && (x.Type == PaymentExceptionTypes.PaymentRequiresManualReview
                    || x.Type == PaymentExceptionTypes.AmountMismatch)
                && x.Status == PaymentExceptionStatus.Pending)
            .ToListAsync(ct);
        foreach (var item in stale)
        {
            item.Status = PaymentExceptionStatus.Resolved;
            item.RequiresManualReview = false;
            item.NextReconciliationAt = null;
            item.LastReconciledAt = dbNow;
        }
    }

    private async Task<PaymentSettlementResult> ParkLateSuccessAsync(
        PaymentAttempt attempt,
        Order order,
        PaymentProviderEvent? providerEvent,
        VerifiedPaymentSuccess success,
        string source,
        DateTime dbNow,
        CancellationToken ct)
    {
        var exception = await db.PaymentExceptions.FirstOrDefaultAsync(
            x => x.PaymentAttemptId == attempt.Id
                && x.Type == PaymentExceptionTypes.LateSuccessRefundPending, ct);
        if (exception is null)
        {
            exception = new PaymentException
            {
                Id = Guid.NewGuid(),
                PaymentAttemptId = attempt.Id,
                Type = PaymentExceptionTypes.LateSuccessRefundPending,
                AmountMinor = attempt.AmountMinor,
                ProviderReference = attempt.ProviderReference,
                Status = PaymentExceptionStatus.Pending,
                CreatedAt = dbNow
            };
            db.PaymentExceptions.Add(exception);
            await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.late_success_refund_pending",
                new { attemptId = attempt.Id, orderId = order.Id, amountMinor = attempt.AmountMinor, reference = attempt.ProviderReference },
                uow.Connection!, uow.Transaction, ct);
        }

        exception.ActualAmountMinor = success.AmountMinor;
        exception.ActualCurrency = success.Currency;
        exception.Provider = attempt.Provider;
        exception.ProviderEventKey = success.ProviderEventKey;
        exception.CreatedBy = success.Source;
        exception.RefundReason ??= RefundReason.SystemError;
        attempt.RefundReason ??= RefundReason.SystemError;
        exception.Reason = source.Length <= 1000 ? source : source[..1000];

        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        if (order.Status != OrderStatus.Paid)
            order.Status = OrderStatus.LateSuccessRefundPending;
        attempt.NextReconciliationAt = null;
        attempt.RequiresManualReview = false;
        attempt.ReconciliationNote = null;
        attempt.LastReconciledAt = dbNow;
        await ResolveManualReviewArtifactsAsync(attempt.Id, dbNow, ct);
        if (providerEvent is not null)
            providerEvent.ResponseJson = JsonSerializer.Serialize(new
            {
                status = "late_success_refund_pending",
                amountMinor = success.AmountMinor,
                currency = success.Currency,
                captureReference = attempt.ProviderTransactionReference
            }, Json);
        await booking.SaveChangesAsync(ct);
        await db.SaveChangesAsync(ct);
        await uow.CommitAsync(ct);
        logger.LogWarning(
            "Late payment success parked for refund: attempt {AttemptId} order {OrderId} source {Source}",
            attempt.Id, order.Id, source);
        return new PaymentSettlementResult(PaymentSettlementOutcome.LateSuccessRefundPending,
            attempt.Id, exception.Id, Detail: source);
    }

    private static async Task LockAsync(ICrossModuleUnitOfWork uow, string sql, Guid id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, uow.Connection, uow.Transaction);
        cmd.Parameters.Add(new NpgsqlParameter("id", id));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
