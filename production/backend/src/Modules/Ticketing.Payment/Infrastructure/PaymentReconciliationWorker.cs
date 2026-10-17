using System.Text.Json;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Infrastructure;

/// <summary>Kết quả một vòng reconciliation — dùng cho log/metrics và cho test gọi trực tiếp.</summary>
public sealed record PaymentReconciliationRunResult(
    int AttemptsChecked,
    int AttemptsSettled,
    int AttemptsExpired,
    int AttemptsResolvedLate,
    int RefundsChecked,
    int RefundsSettled,
    int MarkedManualReview,
    int Unresolved);

/// <summary>
/// PAYMENT-005 — đối soát với provider thật qua <see cref="IPaymentProvider"/>.
///
/// Nguyên tắc:
///  - Mỗi item dùng một scope/DbContext/UoW riêng, dùng một lần (một transaction cho mỗi lần gọi);
///    provider query chạy khi KHÔNG có transaction/DbContext nào đang mở.
///  - Mọi thay đổi trạng thái tài chính đi qua <see cref="IPaymentSettlementService"/> (cùng invariant
///    với webhook/refund); worker chỉ quyết định "hỏi provider" và "ghi lịch retry".
///  - Không tự đánh Paid/Expired/Refunded từ dữ liệu chưa xác minh; hết retry thì giữ nguyên trạng thái
///    và chuyển sang hàng chờ người xử lý (manual review) kèm dấu vết.
/// </summary>
public sealed class PaymentReconciliationWorker(
    IServiceScopeFactory scopes,
    PaymentReconciliationOptions options,
    IConfiguration configuration,
    ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    private static readonly Meter Metrics = new("Ticketing.Payment.Reconciliation");
    private static long _refundPendingCount;
    private static double _refundPendingOldestAge;
    private static long _amountMismatchPendingCount;
    private static double _amountMismatchOldestAge;
    private static long _manualReviewCount;
    private static double _manualReviewOldestAge;
    private readonly PaymentReconciliationOptions _options = options;
    private readonly SemaphoreSlim _refundSubmitGate = new(1, 1);
    private DateTimeOffset _nextRefundSubmitAt;
    private long _refundCircuitOpenUntilUtcTicks;
    private int _consecutiveRefundSubmitFailures;
    private readonly bool _autoRefundPayPalLateSuccessDefault = options.AutoRefundPayPalLateSuccess;
    private readonly bool _autoRefundEventCancellationDefault = options.AutoRefundEventCancellation;
    private bool AutoRefundPayPalLateSuccessEnabled => configuration.GetValue(
        "Payment:Reconciliation:AutoRefundPayPalLateSuccess", _autoRefundPayPalLateSuccessDefault);
    private bool AutoRefundEventCancellationEnabled => configuration.GetValue(
        "Payment:Reconciliation:AutoRefundEventCancellation", _autoRefundEventCancellationDefault);
    private readonly int _lateSuccessRefundAlertAgeSeconds = Math.Max(
        configuration.GetValue("Payment:LateSuccessRefundAlertAgeSeconds", 300), 1);
    private readonly int _amountMismatchAlertAgeSeconds = Math.Max(
        configuration.GetValue("Payment:AmountMismatchAlertAgeSeconds", 300), 1);
    private readonly int _manualReviewAlertAgeSeconds = Math.Max(
        configuration.GetValue("Payment:ManualReviewAlertAgeSeconds", 300), 1);

    static PaymentReconciliationWorker()
    {
        Metrics.CreateObservableGauge("payment_refund_pending_count",
            () => Interlocked.Read(ref _refundPendingCount),
            unit: "orders", description: "Payment exceptions still awaiting a verified refund");
        Metrics.CreateObservableGauge("payment_refund_pending_oldest_age",
            () => Volatile.Read(ref _refundPendingOldestAge),
            unit: "s", description: "Age of the oldest payment exception still awaiting a verified refund");
        Metrics.CreateObservableGauge("payment_amount_mismatch_pending_count",
            () => Interlocked.Read(ref _amountMismatchPendingCount),
            unit: "exceptions", description: "Verified payment amount or currency mismatches awaiting review");
        Metrics.CreateObservableGauge("payment_amount_mismatch_oldest_age",
            () => Volatile.Read(ref _amountMismatchOldestAge),
            unit: "s", description: "Age of the oldest verified payment amount or currency mismatch");
        Metrics.CreateObservableGauge("payment_manual_review_count",
            () => Interlocked.Read(ref _manualReviewCount),
            unit: "exceptions", description: "Payment attempts and exceptions awaiting manual review");
        Metrics.CreateObservableGauge("payment_manual_review_oldest_age",
            () => Volatile.Read(ref _manualReviewOldestAge),
            unit: "s", description: "Age of the oldest payment item awaiting manual review");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Provider reconciliation is disabled by configuration ({Section}); late-success refund queue monitoring remains active.",
                PaymentReconciliationOptions.SectionName);
        }
        else
        {
            logger.LogInformation(
                "Payment reconciliation worker started: interval {Interval}s batch {Batch} maxAttempts {MaxAttempts} providerTimeout {Timeout}s",
                _options.Interval.TotalSeconds, _options.EffectiveBatchSize, _options.EffectiveMaxAttempts,
                _options.ProviderTimeout.TotalSeconds);
        }

        using var timer = new PeriodicTimer(_options.Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await UpdateRefundMetricsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not refresh refund queue metrics; next tick retries.");
            }

            if (!_options.Enabled) continue;

            try
            {
                var result = await RunOnceAsync(stoppingToken);
                if (result.AttemptsChecked + result.RefundsChecked + result.AttemptsExpired > 0)
                    logger.LogInformation("Payment reconciliation run {Result}", result);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Một vòng lỗi không được giết worker; item vẫn giữ nguyên dấu vết trong DB.
                logger.LogError(ex, "Payment reconciliation run failed; next tick retries.");
            }
        }
    }

    /// <summary>Chạy đúng một vòng reconciliation (test gọi trực tiếp, không phụ thuộc timer).</summary>
    public async Task<PaymentReconciliationRunResult> RunOnceAsync(CancellationToken ct)
    {
        // Tất cả deadline/lịch retry trong DB cùng dùng clock của Postgres.
        var now = await ReadDatabaseNowAsync(ct);
        var providerName = await ReadProviderNameAsync(ct);

        int attemptsChecked = 0, attemptsSettled = 0, attemptsExpired = 0, attemptsResolvedLate = 0;
        int refundsChecked = 0, refundsSettled = 0, markedManualReview = 0, unresolved = 0;

        attemptsExpired += await ExpireStaleUnqueryableAttemptsAsync(providerName, now, ct);

        foreach (var candidate in await ReadAttemptCandidatesAsync(providerName, now, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (!await ClaimAttemptAsync(candidate, ct)) continue;
            attemptsChecked++;
            try
            {
                switch (await ReconcileAttemptAsync(candidate, ct))
                {
                    case ItemOutcome.Settled: attemptsSettled++; break;
                    case ItemOutcome.Expired: attemptsExpired++; break;
                    case ItemOutcome.LateResolved: attemptsResolvedLate++; break;
                    case ItemOutcome.ManualReview: markedManualReview++; break;
                    default: unresolved++; break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Một item lỗi (DB/không nhất quán) không được làm chết cả batch: transaction của
                // settlement đã rollback nên state giữ nguyên và vòng sau thử lại.
                unresolved++;
                logger.LogError(ex, "Payment reconciliation failed for attempt {AttemptId}; state preserved.",
                    candidate.Id);
            }
        }

        foreach (var candidate in await ReadLateSuccessRefundCandidatesAsync(providerName, now, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (!await ClaimRefundAsync(candidate, ct)) continue;
            try
            {
                if (await ConvertLateSuccessToRefundAsync(candidate, ct))
                    logger.LogInformation(
                        "Queued idempotent PayPal refund for late-success exception {ExceptionId}.",
                        candidate.ExceptionId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                unresolved++;
                logger.LogError(ex,
                    "Could not queue PayPal refund for late-success exception {ExceptionId}.",
                    candidate.ExceptionId);
            }
        }

        foreach (var candidate in await ReadRefundCandidatesAsync(providerName, now, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (candidate.AutoSubmit
                && string.IsNullOrWhiteSpace(candidate.ProviderRefundReference)
                && IsRefundCircuitOpen())
                continue;
            if (!await ClaimRefundAsync(candidate, ct)) continue;
            refundsChecked++;
            try
            {
                switch (await ReconcileRefundAsync(candidate, ct))
                {
                    case ItemOutcome.Settled: refundsSettled++; break;
                    case ItemOutcome.ManualReview: markedManualReview++; break;
                    default: unresolved++; break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                unresolved++;
                logger.LogError(ex, "Refund reconciliation failed for exception {ExceptionId}; state preserved.",
                    candidate.ExceptionId);
            }
        }

        return new PaymentReconciliationRunResult(attemptsChecked, attemptsSettled, attemptsExpired,
            attemptsResolvedLate, refundsChecked, refundsSettled, markedManualReview, unresolved);
    }

    private async Task UpdateRefundMetricsAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var pending = db.PaymentExceptions.AsNoTracking()
            .Where(x => (x.Type == PaymentExceptionTypes.LateSuccessRefundPending
                    || x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation)
                && x.Status == PaymentExceptionStatus.Pending);
        var count = await pending.LongCountAsync(ct);
        var oldest = await pending.Select(x => (DateTime?)x.CreatedAt).MinAsync(ct);
        var dbNow = await ReadDatabaseNowAsync(db, ct);
        var age = oldest is null ? 0 : Math.Max(0, (DateTime.SpecifyKind(dbNow, DateTimeKind.Utc)
            - DateTime.SpecifyKind(oldest.Value, DateTimeKind.Utc)).TotalSeconds);

        var mismatches = db.PaymentExceptions.AsNoTracking()
            .Where(x => x.Type == PaymentExceptionTypes.AmountMismatch
                && x.Status == PaymentExceptionStatus.Pending);
        var mismatchCount = await mismatches.LongCountAsync(ct);
        var mismatchOldest = await mismatches.Select(x => (DateTime?)x.CreatedAt).MinAsync(ct);
        var mismatchAge = mismatchOldest is null ? 0 : Math.Max(0,
            (DateTime.SpecifyKind(dbNow, DateTimeKind.Utc)
             - DateTime.SpecifyKind(mismatchOldest.Value, DateTimeKind.Utc)).TotalSeconds);

        var pendingManualExceptions = db.PaymentExceptions.AsNoTracking()
            .Where(x => x.Status == PaymentExceptionStatus.Pending
                && (x.RequiresManualReview || x.Type == PaymentExceptionTypes.PaymentRequiresManualReview));
        var manualExceptions = pendingManualExceptions
            .Where(x => x.ManualReviewAcknowledgedAt == null);
        var manualAttempts = db.PaymentAttempts.AsNoTracking()
            .Where(x => x.RequiresManualReview && !pendingManualExceptions.Any(e => e.PaymentAttemptId == x.Id));
        var manualCount = await manualExceptions.LongCountAsync(ct) + await manualAttempts.LongCountAsync(ct);
        var manualExceptionOldest = await manualExceptions.Select(x => (DateTime?)x.CreatedAt).MinAsync(ct);
        var manualAttemptOldest = await manualAttempts.Select(x => (DateTime?)x.CreatedAt).MinAsync(ct);
        var manualOldest = new[] { manualExceptionOldest, manualAttemptOldest }
            .Where(value => value.HasValue).Select(value => value!.Value).DefaultIfEmpty().Min();
        var manualAge = manualExceptionOldest is null && manualAttemptOldest is null
            ? 0
            : Math.Max(0, (DateTime.SpecifyKind(dbNow, DateTimeKind.Utc)
                - DateTime.SpecifyKind(manualOldest, DateTimeKind.Utc)).TotalSeconds);

        Interlocked.Exchange(ref _refundPendingCount, count);
        Volatile.Write(ref _refundPendingOldestAge, age);
        Interlocked.Exchange(ref _amountMismatchPendingCount, mismatchCount);
        Volatile.Write(ref _amountMismatchOldestAge, mismatchAge);
        Interlocked.Exchange(ref _manualReviewCount, manualCount);
        Volatile.Write(ref _manualReviewOldestAge, manualAge);
        if (age >= _lateSuccessRefundAlertAgeSeconds)
        {
            logger.LogCritical(
                "Refund queue oldest item is {AgeSeconds:F0}s old (alert threshold {ThresholdSeconds}s; pending {Count}).",
                age, _lateSuccessRefundAlertAgeSeconds, count);
        }

        if (mismatchAge >= _amountMismatchAlertAgeSeconds)
            logger.LogCritical(
                "Payment amount mismatch oldest item is {AgeSeconds:F0}s old (alert threshold {ThresholdSeconds}s; pending {Count}).",
                mismatchAge, _amountMismatchAlertAgeSeconds, mismatchCount);

        if (manualAge >= _manualReviewAlertAgeSeconds)
            logger.LogCritical(
                "Payment manual-review oldest item is {AgeSeconds:F0}s old (alert threshold {ThresholdSeconds}s; pending {Count}).",
                manualAge, _manualReviewAlertAgeSeconds, manualCount);
    }

    private async Task<bool> ClaimAttemptAsync(AttemptCandidate candidate, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var row = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == candidate.Id, ct);
        var now = await ReadDatabaseNowAsync(db, ct);
        if (row is null || row.Status is PaymentStatus.Paid or PaymentStatus.Refunded
            || row.RequiresManualReview || row.NextReconciliationAt > now
            || row.ReconciliationAttempts != candidate.ReconciliationAttempts) return false;
        if (row.ReconciliationAttempts >= _options.EffectiveMaxAttempts)
        {
            row.RequiresManualReview = true;
            row.ReconciliationNote = "retry_budget_exhausted_after_interruption";
            await EnsureManualReviewExceptionAsync(db, row, row.ReconciliationNote, now, ct);
        }
        else
        {
            row.ReconciliationAttempts++;
            row.LastReconciledAt = now;
            // Persist the budget BEFORE HTTP. Counter concurrency token selects one replica;
            // the schedule doubles as a crash lease, longer than the provider timeout.
            row.NextReconciliationAt = now + _options.ProviderTimeout + _options.Backoff(row.ReconciliationAttempts);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return false; }
        return !row.RequiresManualReview;
    }

    private async Task<bool> ClaimRefundAsync(RefundCandidate candidate, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var row = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        var now = await ReadDatabaseNowAsync(db, ct);
        if (row is null || row.Type != candidate.ExceptionType || row.Status != PaymentExceptionStatus.Pending
            || row.RequiresManualReview || row.NextReconciliationAt > now
            || row.ReconciliationAttempts != candidate.ReconciliationAttempts) return false;
        if (row.ReconciliationAttempts >= _options.EffectiveMaxAttempts)
        {
            row.RequiresManualReview = true;
            row.ReconciliationNote = "retry_budget_exhausted_after_interruption";
        }
        else
        {
            row.ReconciliationAttempts++;
            row.LastReconciledAt = now;
            row.NextReconciliationAt = now + _options.ProviderTimeout + _options.Backoff(row.ReconciliationAttempts);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return false; }
        return !row.RequiresManualReview;
    }

    private enum ItemOutcome { Settled, Expired, LateResolved, Unresolved, ManualReview }

    private sealed record AttemptCandidate(
        Guid Id, string ProviderReference, PaymentStatus Status, long AmountMinor, string Currency,
        int ReconciliationAttempts, DateTime ExpiresAt);

    private sealed record RefundCandidate(
        Guid ExceptionId, Guid PaymentAttemptId, string ExceptionType, string? Reason, string? ProviderRefundReference,
        long AmountMinor, string Currency, int ReconciliationAttempts,
        string? ProviderCaptureReference, string? ProviderRequestId, bool AutoSubmit);

    private async Task<string> ReadProviderNameAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<IPaymentProvider>().ProviderName;
    }

    private async Task<DateTime> ReadDatabaseNowAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await ReadDatabaseNowAsync(scope.ServiceProvider.GetRequiredService<PaymentDbContext>(), ct);
    }

    private static async Task<DateTime> ReadDatabaseNowAsync(PaymentDbContext db, CancellationToken ct) =>
        db.Database.IsRelational()
            ? await db.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync(ct)
            : DateTime.UtcNow;

    /// <summary>
    /// Provider không hỗ trợ query (ví dụ VNPAY hiện chỉ có IPN): giữ hành vi cũ — expire attempt
    /// Pending quá hạn (sau grace), vì không có nguồn xác minh nào khác.
    /// </summary>
    private async Task<int> ExpireStaleUnqueryableAttemptsAsync(string providerName, DateTime now, CancellationToken ct)
    {
        var cutoff = now - _options.ExpiryGrace;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var stale = await db.PaymentAttempts
            .Where(x => x.Status == PaymentStatus.Pending
                && x.Provider != providerName
                && !x.RequiresManualReview
                && x.ExpiresAt <= cutoff)
            .OrderBy(x => x.ExpiresAt)
            .Take(_options.EffectiveBatchSize)
            .ToListAsync(ct);
        if (stale.Count == 0) return 0;

        foreach (var attempt in stale)
        {
            // Conditional update: nếu một webhook vừa settle row này, UPDATE không khớp và
            // trạng thái tài chính đã ghi không bị ghi đè.
            db.Entry(attempt).Property(x => x.Status).OriginalValue = PaymentStatus.Pending;
            attempt.Status = PaymentStatus.Expired;
            attempt.NextReconciliationAt = null;
            attempt.LastReconciledAt = now;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Payment reconciliation expired {Count} attempts for provider without query support ({Provider})",
            stale.Count, providerName);
        return stale.Count;
    }

    private async Task<IReadOnlyList<AttemptCandidate>> ReadAttemptCandidatesAsync(
        string providerName, DateTime now, CancellationToken ct)
    {
        var cutoff = now - _options.ExpiryGrace;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.PaymentAttempts.AsNoTracking()
            .Where(x => x.Provider == providerName
                && !x.RequiresManualReview
                && (x.NextReconciliationAt == null || x.NextReconciliationAt <= now)
                // Unknown: cần xác minh lại. Pending quá hạn + hết grace: hỏi provider TRƯỚC khi kết luận Expired.
                && (x.Status == PaymentStatus.UnknownPendingReconciliation
                    || (x.Status == PaymentStatus.Pending && (x.CreatedAt <= cutoff || x.ExpiresAt <= now))
                    // Retry a PayPal no-capture expiry after its scheduled delay. A failed
                    // checkout has only our local request id and must never be queried as an order.
                    || (providerName == "PayPal" && x.Status == PaymentStatus.Expired
                        && x.NextReconciliationAt != null
                        && x.ReconciliationNote != "checkout_creation_failed_no_approval_url"))
                // Attempt đang có việc chờ xử lý (refund/late success) thuộc nhánh refund, không query lại ở đây.
                && !db.PaymentExceptions.Any(e => e.PaymentAttemptId == x.Id && e.Status == PaymentExceptionStatus.Pending))
            .OrderBy(x => x.NextReconciliationAt ?? x.CreatedAt)
            .Take(_options.EffectiveBatchSize)
            .Select(x => new AttemptCandidate(x.Id, x.ProviderReference, x.Status, x.AmountMinor, x.Currency,
                x.ReconciliationAttempts, x.ExpiresAt))
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<RefundCandidate>> ReadRefundCandidatesAsync(
        string providerName, DateTime now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await (from exception in db.PaymentExceptions.AsNoTracking()
                      join attempt in db.PaymentAttempts.AsNoTracking() on exception.PaymentAttemptId equals attempt.Id
                      where exception.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation
                          && exception.Status == PaymentExceptionStatus.Pending
                          && (exception.ProviderRefundReference != null
                              || exception.Reason == PaymentExceptionTypes.AutomaticLateSuccessRefund
                              || (exception.Reason != null &&
                                  (exception.Reason.StartsWith(PaymentExceptionTypes.EventCancellationRefundReasonPrefix)
                                   || exception.Reason.StartsWith(PaymentExceptionTypes.ShowCancellationRefundReasonPrefix)))
                              || exception.CreatedAt <= now - _options.ExpiryGrace)
                          && !exception.RequiresManualReview
                          // Stop switch prevents new refund submissions immediately. Refunds
                          // already accepted by PayPal may still be queried to resolve status.
                          && (exception.Reason != PaymentExceptionTypes.AutomaticLateSuccessRefund
                              || exception.ProviderRefundReference != null
                              || AutoRefundPayPalLateSuccessEnabled)
                          && ((exception.Reason == null
                               || (!exception.Reason.StartsWith(PaymentExceptionTypes.EventCancellationRefundReasonPrefix)
                                   && !exception.Reason.StartsWith(PaymentExceptionTypes.ShowCancellationRefundReasonPrefix)))
                              || exception.ProviderRefundReference != null
                              || AutoRefundEventCancellationEnabled)
                          && (exception.NextReconciliationAt == null || exception.NextReconciliationAt <= now)
                          && attempt.Provider == providerName
                      orderby exception.NextReconciliationAt ?? exception.CreatedAt
                      select new RefundCandidate(exception.Id, attempt.Id, exception.Type, exception.Reason,
                          exception.ProviderRefundReference, exception.AmountMinor, attempt.Currency,
                          exception.ReconciliationAttempts, attempt.ProviderTransactionReference,
                          exception.ProviderRequestId,
                          exception.Reason == PaymentExceptionTypes.AutomaticLateSuccessRefund
                              || (AutoRefundEventCancellationEnabled && exception.Reason != null
                                  && (exception.Reason.StartsWith(PaymentExceptionTypes.EventCancellationRefundReasonPrefix)
                                      || exception.Reason.StartsWith(PaymentExceptionTypes.ShowCancellationRefundReasonPrefix)))))
            .Take(_options.EffectiveBatchSize)
            .ToListAsync(ct);
    }

    private async Task<IReadOnlyList<RefundCandidate>> ReadLateSuccessRefundCandidatesAsync(
        string providerName, DateTime now, CancellationToken ct)
    {
        if (!AutoRefundPayPalLateSuccessEnabled
            || !string.Equals(providerName, "PayPal", StringComparison.OrdinalIgnoreCase)) return [];

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await (from exception in db.PaymentExceptions.AsNoTracking()
                      join attempt in db.PaymentAttempts.AsNoTracking() on exception.PaymentAttemptId equals attempt.Id
                      where exception.Type == PaymentExceptionTypes.LateSuccessRefundPending
                          && exception.Status == PaymentExceptionStatus.Pending
                          && !exception.RequiresManualReview
                          && (exception.NextReconciliationAt == null || exception.NextReconciliationAt <= now)
                          && attempt.Provider == providerName
                          && !db.PaymentExceptions.Any(other => other.PaymentAttemptId == attempt.Id
                              && other.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation
                              && other.Status == PaymentExceptionStatus.Pending)
                      orderby exception.NextReconciliationAt ?? exception.CreatedAt
                      select new RefundCandidate(exception.Id, attempt.Id, exception.Type, exception.Reason,
                          exception.ProviderRefundReference, exception.AmountMinor, attempt.Currency,
                          exception.ReconciliationAttempts, attempt.ProviderTransactionReference,
                          exception.ProviderRequestId, false))
            .Take(_options.EffectiveBatchSize)
            .ToListAsync(ct);
    }

    private async Task<bool> ConvertLateSuccessToRefundAsync(RefundCandidate candidate, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null || exception.Type != PaymentExceptionTypes.LateSuccessRefundPending
            || exception.Status != PaymentExceptionStatus.Pending
            || exception.ReconciliationAttempts != candidate.ReconciliationAttempts + 1)
            return false;

        var orderId = await db.PaymentAttempts.AsNoTracking()
            .Where(x => x.Id == candidate.PaymentAttemptId)
            .Select(x => x.OrderId)
            .SingleAsync(ct);
        if (transaction is not null)
        {
            // Settlement takes this same row lock before deciding whether another attempt
            // may become Paid. The check below therefore cannot race an in-flight settlement.
            await using var lockOrder = new NpgsqlCommand(
                "SELECT \"Id\" FROM \"orders\" WHERE \"Id\" = @order_id FOR UPDATE",
                (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)transaction.GetDbTransaction());
            lockOrder.Parameters.AddWithValue("order_id", orderId);
            await lockOrder.ExecuteScalarAsync(ct);
        }

        if (await db.PaymentExceptions.AnyAsync(x => x.PaymentAttemptId == candidate.PaymentAttemptId
                && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation
                && x.Status == PaymentExceptionStatus.Pending, ct))
            return false;

        exception.Type = PaymentExceptionTypes.RefundPendingProviderConfirmation;
        exception.IdempotencyKey = exception.Id.ToString("N");
        exception.ProviderRequestId ??= exception.Id.ToString("N");
        // Candidate.ProviderCaptureReference comes from this exception's own attempt.
        // If another attempt already paid the order, this safely refunds only the extra capture.
        exception.Reason = PaymentExceptionTypes.AutomaticLateSuccessRefund;
        exception.ReconciliationAttempts = 0;
        exception.NextReconciliationAt = null;
        exception.LastReconciledAt = await ReadDatabaseNowAsync(db, ct);
        exception.ReconciliationNote = null;
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // An admin refund may have won the unique (attempt, refund-type) race. It owns
            // the single logical refund now; never submit a second provider refund.
            return false;
        }
    }

    private async Task<ItemOutcome> ReconcileAttemptAsync(AttemptCandidate candidate, CancellationToken ct)
    {
        PaymentProviderQueryResult result;
        try
        {
            result = await QueryProviderAsync((provider, token) =>
                provider.QueryPaymentAsync(candidate.ProviderReference, token), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsTransientProviderFailure(ex))
        {
            return await DeferAsync(candidate.Id, candidate.ReconciliationAttempts,
                ProviderFailureNote("provider_query_failed", ex), ct);
        }

        if (result.Status == PaymentProviderStatus.Succeeded)
        {
            var settlement = await SettlePaymentAsync(candidate.Id, result, ct);
            switch (settlement.Outcome)
            {
                case PaymentSettlementOutcome.Settled:
                case PaymentSettlementOutcome.Duplicate:
                    return ItemOutcome.Settled;
                case PaymentSettlementOutcome.LateSuccessRefundPending:
                    return ItemOutcome.LateResolved;
                case PaymentSettlementOutcome.AmountMismatch:
                case PaymentSettlementOutcome.ReferenceMismatch:
                case PaymentSettlementOutcome.MoneyUnverified:
                case PaymentSettlementOutcome.CaptureUnverified:
                    // Discrepancy tài chính (thiếu/sai tiền, thiếu capture reference): không đổi state,
                    // chuyển ngay cho người xử lý.
                    return await ParkForManualReviewAsync(candidate.Id,
                        settlement.Detail ?? settlement.Outcome.ToString(), ct);
                case PaymentSettlementOutcome.NotFound:
                    return ItemOutcome.Unresolved;
                case PaymentSettlementOutcome.InventoryUnavailable:
                    return await DeferAsync(candidate.Id, candidate.ReconciliationAttempts,
                        "inventory_unavailable_after_verified_payment", ct);
                default:
                    return await DeferAsync(candidate.Id, candidate.ReconciliationAttempts,
                        $"settlement_{settlement.Outcome}", ct);
            }
        }

        if (result.Status == PaymentProviderStatus.Failed)
        {
            // Provider xác nhận không có tiền.
            if (candidate.Status == PaymentStatus.Pending) return await ExpireAsync(candidate.Id, ct);
            if (candidate.Status == PaymentStatus.Expired) return await ConfirmExpiredAsync(candidate.Id, ct);
            return await ParkForManualReviewAsync(candidate.Id, "provider_reports_failed_after_unknown", ct);
        }

        // Pending/Unknown is not proof of failure; keep querying after local expiry.
        return await DeferAsync(candidate.Id, candidate.ReconciliationAttempts,
            $"provider_status_{result.Status}", ct);
    }

    private async Task<ItemOutcome> ReconcileRefundAsync(RefundCandidate candidate, CancellationToken ct)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var paymentDb = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var bookingDb = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
            var orderId = await paymentDb.PaymentAttempts.AsNoTracking()
                .Where(attempt => attempt.Id == candidate.PaymentAttemptId)
                .Select(attempt => (Guid?)attempt.OrderId).SingleOrDefaultAsync(ct);
            if (orderId is Guid id && await bookingDb.Orders.AsNoTracking()
                    .AnyAsync(order => order.Id == id && order.PayoutStatus == PayoutStatus.PayoutConfirmed, ct))
                return await ParkRefundForManualReviewAsync(candidate, "payout_confirmed_refund_blocked", ct);
        }

        if (string.IsNullOrWhiteSpace(candidate.ProviderRefundReference))
        {
            if (!candidate.AutoSubmit && string.IsNullOrWhiteSpace(candidate.ProviderRequestId))
                return await ParkRefundForManualReviewAsync(candidate, "missing_provider_refund_reference_after_timeout", ct);
            if (string.IsNullOrWhiteSpace(candidate.ProviderCaptureReference))
                return await ParkRefundForManualReviewAsync(candidate, "missing_provider_capture_reference", ct);

            await ThrottleRefundSubmissionAsync(ct);
            PaymentProviderRefundResult submitted;
            try
            {
                submitted = await QueryProviderAsync((provider, token) => provider.CreateRefundAsync(
                    new PaymentProviderRefundRequest(
                        candidate.ProviderCaptureReference,
                        candidate.AmountMinor,
                        candidate.Currency,
                        candidate.ProviderRequestId ?? candidate.ExceptionId.ToString("N"),
                        ProviderRefundReason(candidate)), token), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransientProviderFailure(ex))
            {
                // Retry uses the same exception ID as PayPal-Request-Id. If PayPal accepted
                // the first request but its response was lost, the retry resolves that same refund.
                RecordRefundSubmitFailure(ex.GetType().Name);
                return await DeferRefundAsync(candidate, ProviderFailureNote("provider_refund_submit_failed", ex), ct);
            }

            if (string.IsNullOrWhiteSpace(submitted.ProviderRefundReference))
            {
                RecordRefundSubmitFailure("provider_refund_reference_missing");
                return await ParkRefundForManualReviewAsync(candidate, "provider_refund_reference_missing", ct);
            }
            if (submitted.Status == PaymentProviderStatus.Failed)
            {
                RecordRefundSubmitFailure("provider_rejected_automatic_refund");
                return await ParkRefundForManualReviewAsync(candidate, "provider_rejected_automatic_refund", ct);
            }

            RecordRefundSubmitSuccess();

            if (submitted.Status == PaymentProviderStatus.Succeeded)
                return await SettleVerifiedRefundAsync(candidate, submitted.ProviderRefundReference,
                    submitted.AmountMinor, submitted.Currency, "late_success_auto_refund", ct);

            if (!await StoreProviderRefundReferenceAsync(candidate, submitted.ProviderRefundReference, ct))
                return ItemOutcome.Unresolved;
            return await DeferRefundAsync(candidate, $"provider_refund_status_{submitted.Status}", ct);
        }

        PaymentProviderQueryResult result;
        try
        {
            result = await QueryProviderAsync((provider, token) =>
                provider.QueryRefundAsync(candidate.ProviderRefundReference, token), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsTransientProviderFailure(ex))
        {
            return await DeferRefundAsync(candidate, ProviderFailureNote("provider_refund_query_failed", ex), ct);
        }

        if (!string.Equals(result.ProviderReference, candidate.ProviderRefundReference, StringComparison.Ordinal)
            || !string.Equals(result.RefundReference, candidate.ProviderRefundReference, StringComparison.Ordinal))
            return await ParkRefundForManualReviewAsync(candidate, "refund_reference_mismatch", ct);

        if (result.Status != PaymentProviderStatus.Succeeded)
        {
            // Once a provider refund reference exists, query it; never create another refund.
            return result.Status == PaymentProviderStatus.Failed
                ? await ParkRefundForManualReviewAsync(candidate, "provider_reports_refund_failed", ct)
                : await DeferRefundAsync(candidate, $"provider_refund_status_{result.Status}", ct);
        }

        return await SettleVerifiedRefundAsync(candidate, result.RefundReference,
            result.AmountMinor, result.Currency, "reconciliation", ct);
    }

    private static string ProviderRefundReason(RefundCandidate candidate)
    {
        if (candidate.Reason?.StartsWith(PaymentExceptionTypes.EventCancellationRefundReasonPrefix, StringComparison.Ordinal) == true)
            return $"Event cancelled: {candidate.Reason[PaymentExceptionTypes.EventCancellationRefundReasonPrefix.Length..]}";
        if (candidate.Reason?.StartsWith(PaymentExceptionTypes.ShowCancellationRefundReasonPrefix, StringComparison.Ordinal) == true)
            return candidate.Reason[PaymentExceptionTypes.ShowCancellationRefundReasonPrefix.Length..];
        return "Late payment after order expiry";
    }

    private bool IsRefundCircuitOpen() =>
        Interlocked.Read(ref _refundCircuitOpenUntilUtcTicks) > DateTime.UtcNow.Ticks;

    private async Task ThrottleRefundSubmissionAsync(CancellationToken ct)
    {
        await _refundSubmitGate.WaitAsync(ct);
        try
        {
            var delay = _nextRefundSubmitAt - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            _nextRefundSubmitAt = DateTimeOffset.UtcNow + _options.RefundMinInterval;
        }
        finally
        {
            _refundSubmitGate.Release();
        }
    }

    private void RecordRefundSubmitFailure(string reason)
    {
        var failures = Interlocked.Increment(ref _consecutiveRefundSubmitFailures);
        if (failures < _options.EffectiveRefundCircuitBreakerFailureThreshold) return;

        var openUntil = DateTimeOffset.UtcNow + _options.RefundCircuitBreakerOpenDuration;
        Interlocked.Exchange(ref _refundCircuitOpenUntilUtcTicks, openUntil.UtcDateTime.Ticks);
        logger.LogCritical(
            "Automatic refund circuit opened for {OpenSeconds}s after {FailureCount} consecutive provider submission failures; latest failure {Reason}.",
            _options.RefundCircuitBreakerOpenDuration.TotalSeconds, failures, reason);
    }

    private void RecordRefundSubmitSuccess()
    {
        Interlocked.Exchange(ref _consecutiveRefundSubmitFailures, 0);
        Interlocked.Exchange(ref _refundCircuitOpenUntilUtcTicks, 0);
    }

    private async Task<ItemOutcome> SettleVerifiedRefundAsync(
        RefundCandidate candidate, string? refundReference, long? amountMinor, string? currency,
        string source, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refundReference))
            return await ParkRefundForManualReviewAsync(candidate, "refund_reference_missing", ct);
        if (amountMinor is not long amount || string.IsNullOrWhiteSpace(currency))
            return await ParkRefundForManualReviewAsync(candidate, "refund_money_unverified", ct);
        if (amount != candidate.AmountMinor)
            return await ParkRefundForManualReviewAsync(candidate,
                $"refund_amount_mismatch expected={candidate.AmountMinor} provider={amount}", ct);
        if (!string.Equals(currency, candidate.Currency, StringComparison.OrdinalIgnoreCase))
            return await ParkRefundForManualReviewAsync(candidate,
                $"refund_currency_mismatch expected={candidate.Currency} provider={currency}", ct);

        var settlement = await SettleRefundAsync(candidate.ExceptionId, refundReference, amount, currency, source, ct);
        return settlement.Outcome switch
        {
            PaymentSettlementOutcome.Settled => ItemOutcome.Settled,
            PaymentSettlementOutcome.AlreadyResolved => ItemOutcome.Settled,
            _ => await ParkRefundForManualReviewAsync(candidate, settlement.Detail ?? settlement.Outcome.ToString(), ct)
        };
    }

    private async Task<bool> StoreProviderRefundReferenceAsync(
        RefundCandidate candidate, string providerRefundReference, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null || exception.Status != PaymentExceptionStatus.Pending
            || exception.ReconciliationAttempts != candidate.ReconciliationAttempts + 1)
            return false;
        if (exception.ProviderRefundReference is not null
            && exception.ProviderRefundReference != providerRefundReference)
        {
            exception.RequiresManualReview = true;
            exception.ReconciliationNote = "provider_refund_reference_mismatch";
            exception.NextReconciliationAt = null;
            await db.SaveChangesAsync(ct);
            return false;
        }

        exception.ProviderRefundReference = providerRefundReference;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<PaymentSettlementResult> SettlePaymentAsync(
        Guid attemptId, PaymentProviderQueryResult result, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settlement = scope.ServiceProvider.GetRequiredService<IPaymentSettlementService>();
        return await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attemptId,
            result.ProviderReference,
            // Provider event dedup chỉ áp cho webhook (có event id); query idempotent theo state machine.
            ProviderEventKey: null,
            result.TransactionReference,
            result.AmountMinor,
            result.Currency,
            Source: "reconciliation"), ct);
    }

    private async Task<PaymentSettlementResult> SettleRefundAsync(
        Guid refundExceptionId, string providerRefundReference, long amountMinor, string currency,
        string source, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settlement = scope.ServiceProvider.GetRequiredService<IPaymentSettlementService>();
        return await settlement.ApplyVerifiedRefundAsync(
            refundExceptionId, providerRefundReference, amountMinor, currency, source, ct);
    }

    /// <summary>Provider trả lời nhưng chưa kết luận được: giữ nguyên trạng thái, ghi lịch retry + dấu vết.</summary>
    private async Task<ItemOutcome> DeferAsync(Guid attemptId, int attempts, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return ItemOutcome.Unresolved;
        // Item vừa được webhook/settlement giải quyết: không ghi đè bằng lịch retry hay cờ manual review.
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return ItemOutcome.Settled;
        if (attempt.ReconciliationAttempts != attempts + 1) return ItemOutcome.Unresolved;
        if (attempt.Status == PaymentStatus.Pending && attempt.ExpiresAt <= now)
            attempt.Status = PaymentStatus.UnknownPendingReconciliation;

        var next = attempts + 1;
        attempt.ReconciliationAttempts = next;
        attempt.LastReconciledAt = now;
        attempt.ReconciliationNote = Truncate(note, 500);

        if (next >= _options.EffectiveMaxAttempts)
        {
            attempt.RequiresManualReview = true;
            attempt.NextReconciliationAt = null;
            await EnsureManualReviewExceptionAsync(db, attempt, note, now, ct);
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Payment attempt {AttemptId} exhausted reconciliation ({Attempts}); parked for manual review: {Note}",
                attemptId, next, note);
            return ItemOutcome.ManualReview;
        }

        attempt.NextReconciliationAt = now + _options.Backoff(next);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Payment attempt {AttemptId} reconciliation deferred (attempt {Attempts}, next {Next}): {Note}",
            attemptId, next, attempt.NextReconciliationAt, note);
        return ItemOutcome.Unresolved;
    }

    private async Task<ItemOutcome> DeferRefundAsync(RefundCandidate candidate, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null) return ItemOutcome.Unresolved;

        if (exception.Status != PaymentExceptionStatus.Pending) return ItemOutcome.Settled;
        if (exception.ReconciliationAttempts != candidate.ReconciliationAttempts + 1) return ItemOutcome.Unresolved;
        var next = candidate.ReconciliationAttempts + 1;
        exception.ReconciliationAttempts = next;
        exception.LastReconciledAt = now;
        exception.ReconciliationNote = Truncate(note, 500);
        if (next >= _options.EffectiveMaxAttempts)
        {
            exception.RequiresManualReview = true;
            exception.NextReconciliationAt = null;
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Refund {ExceptionId} exhausted reconciliation ({Attempts}); parked for manual review: {Note}",
                candidate.ExceptionId, next, note);
            return ItemOutcome.ManualReview;
        }

        exception.NextReconciliationAt = now + _options.Backoff(next);
        await db.SaveChangesAsync(ct);
        return ItemOutcome.Unresolved;
    }

    /// <summary>Provider xác nhận không có tiền và attempt vẫn Pending quá hạn → Expired (conditional update).</summary>
    private async Task<ItemOutcome> ExpireAsync(Guid attemptId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null || attempt.Status != PaymentStatus.Pending) return ItemOutcome.Unresolved;

        db.Entry(attempt).Property(x => x.Status).OriginalValue = PaymentStatus.Pending;
        attempt.Status = PaymentStatus.Expired;
        attempt.NextReconciliationAt = now + _options.Interval;
        attempt.LastReconciledAt = now;
        attempt.ReconciliationNote = "provider_reports_no_capture";
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Webhook/settlement vừa thắng race — không ghi đè trạng thái tài chính.
            logger.LogInformation("Attempt {AttemptId} changed state during expiry; left as is.", attemptId);
            return ItemOutcome.Unresolved;
        }

        return ItemOutcome.Expired;
    }

    private async Task<ItemOutcome> ConfirmExpiredAsync(Guid attemptId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return ItemOutcome.Unresolved;
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return ItemOutcome.Settled;
        if (attempt.Status != PaymentStatus.Expired) return ItemOutcome.Unresolved;

        attempt.NextReconciliationAt = null;
        attempt.LastReconciledAt = now;
        attempt.ReconciliationNote = "provider_reports_no_capture_confirmed";
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ItemOutcome.Unresolved;
        }

        return ItemOutcome.Expired;
    }

    private async Task<ItemOutcome> ParkForManualReviewAsync(Guid attemptId, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return ItemOutcome.Unresolved;
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return ItemOutcome.Settled;

        attempt.RequiresManualReview = true;
        attempt.NextReconciliationAt = null;
        attempt.LastReconciledAt = now;
        attempt.ReconciliationNote = Truncate(note, 500);
        await EnsureManualReviewExceptionAsync(db, attempt, note, now, ct);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Payment attempt {AttemptId} requires manual review: {Note}", attemptId, note);
        return ItemOutcome.ManualReview;
    }

    private async Task<ItemOutcome> ParkRefundForManualReviewAsync(RefundCandidate candidate, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var now = await ReadDatabaseNowAsync(db, ct);
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null) return ItemOutcome.Unresolved;

        exception.RequiresManualReview = true;
        exception.NextReconciliationAt = null;
        exception.LastReconciledAt = now;
        exception.ReconciliationNote = Truncate(note, 500);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Refund {ExceptionId} requires manual review: {Note}", candidate.ExceptionId, note);
        return ItemOutcome.ManualReview;
    }

    /// <summary>Đưa item vào hàng chờ người xử lý qua model exception sẵn có (admin queue đọc được).</summary>
    private static async Task EnsureManualReviewExceptionAsync(
        PaymentDbContext db, PaymentAttempt attempt, string note, DateTime dbNow, CancellationToken ct)
    {
        var exists = await db.PaymentExceptions.AnyAsync(
            x => x.PaymentAttemptId == attempt.Id
                && (x.Type == PaymentExceptionTypes.PaymentRequiresManualReview
                    || x.Type == PaymentExceptionTypes.AmountMismatch), ct);
        if (exists) return;

        db.PaymentExceptions.Add(new PaymentException
        {
            Id = Guid.NewGuid(),
            PaymentAttemptId = attempt.Id,
            Type = PaymentExceptionTypes.PaymentRequiresManualReview,
            AmountMinor = attempt.AmountMinor,
            ProviderReference = attempt.ProviderReference,
            Reason = Truncate(note, 1000),
            Status = PaymentExceptionStatus.Pending,
            CreatedAt = dbNow
        });
    }

    private async Task<T> QueryProviderAsync<T>(
        Func<IPaymentProvider, CancellationToken, Task<T>> query, CancellationToken ct)
    {
        // Scope chỉ để resolve provider; KHÔNG mở DbContext/transaction quanh lời gọi HTTP.
        await using var scope = scopes.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.ProviderTimeout);
        return await query(provider, timeout.Token);
    }

    private static bool IsTransientProviderFailure(Exception ex) =>
        ex is HttpRequestException or TimeoutException or OperationCanceledException
            or JsonException or InvalidOperationException;

    /// <summary>
    /// Ghi dấu lỗi provider kèm lý do ngắn (adapter của mình chỉ phát message an toàn: mã HTTP,
    /// mismatch amount/reference — không chứa token/payload thô) để người xử lý biết vì sao phải can thiệp.
    /// </summary>
    private static string ProviderFailureNote(string prefix, Exception ex) =>
        Truncate($"{prefix}:{ex.GetType().Name}:{ex.Message}", 400);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
