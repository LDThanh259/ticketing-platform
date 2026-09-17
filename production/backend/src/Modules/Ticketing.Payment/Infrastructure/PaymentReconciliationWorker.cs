using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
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
    ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    private readonly PaymentReconciliationOptions _options = options;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Payment reconciliation worker disabled by configuration ({Section}).",
                PaymentReconciliationOptions.SectionName);
            return;
        }

        logger.LogInformation(
            "Payment reconciliation worker started: interval {Interval}s batch {Batch} maxAttempts {MaxAttempts} providerTimeout {Timeout}s",
            _options.Interval.TotalSeconds, _options.EffectiveBatchSize, _options.EffectiveMaxAttempts,
            _options.ProviderTimeout.TotalSeconds);

        using var timer = new PeriodicTimer(_options.Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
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
        // now của worker chỉ dùng cho lịch retry/backoff; mọi quyết định tài chính dùng DB now
        // bên trong transaction của settlement service.
        var now = DateTime.UtcNow;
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

        foreach (var candidate in await ReadRefundCandidatesAsync(providerName, now, ct))
        {
            ct.ThrowIfCancellationRequested();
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

    private async Task<bool> ClaimAttemptAsync(AttemptCandidate candidate, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var row = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == candidate.Id, ct);
        var now = DateTime.UtcNow;
        if (row is null || row.Status is PaymentStatus.Paid or PaymentStatus.Refunded
            || row.RequiresManualReview || row.NextReconciliationAt > now
            || row.ReconciliationAttempts != candidate.ReconciliationAttempts) return false;
        if (row.ReconciliationAttempts >= _options.EffectiveMaxAttempts)
        {
            row.RequiresManualReview = true;
            row.ReconciliationNote = "retry_budget_exhausted_after_interruption";
            await EnsureManualReviewExceptionAsync(db, row, row.ReconciliationNote, ct);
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
        var now = DateTime.UtcNow;
        if (row is null || row.Status != PaymentExceptionStatus.Pending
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
        Guid ExceptionId, Guid PaymentAttemptId, string ProviderRefundReference,
        long AmountMinor, string Currency, int ReconciliationAttempts);

    private async Task<string> ReadProviderNameAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<IPaymentProvider>().ProviderName;
    }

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
                    || (x.Status == PaymentStatus.Pending && (x.CreatedAt <= cutoff || x.ExpiresAt <= now)))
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
                          && (exception.ProviderRefundReference != null || exception.CreatedAt <= now - _options.ExpiryGrace)
                          && !exception.RequiresManualReview
                          && (exception.NextReconciliationAt == null || exception.NextReconciliationAt <= now)
                          && attempt.Provider == providerName
                      orderby exception.NextReconciliationAt ?? exception.CreatedAt
                      select new RefundCandidate(exception.Id, attempt.Id, exception.ProviderRefundReference!,                          exception.AmountMinor, attempt.Currency, exception.ReconciliationAttempts))
            .Take(_options.EffectiveBatchSize)
            .ToListAsync(ct);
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
            return await ParkForManualReviewAsync(candidate.Id, "provider_reports_failed_after_unknown", ct);
        }

        // Pending/Unknown is not proof of failure; keep querying after local expiry.
        return await DeferAsync(candidate.Id, candidate.ReconciliationAttempts,
            $"provider_status_{result.Status}", ct);
    }

    private async Task<ItemOutcome> ReconcileRefundAsync(RefundCandidate candidate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(candidate.ProviderRefundReference))
            return await ParkRefundForManualReviewAsync(candidate, "missing_provider_refund_reference_after_timeout", ct);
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
            // Refund Failed/Unknown: KHÔNG bao giờ gửi lại refund (không blind resend) — người xử lý quyết định.
            return result.Status == PaymentProviderStatus.Failed
                ? await ParkRefundForManualReviewAsync(candidate, "provider_reports_refund_failed", ct)
                : await DeferRefundAsync(candidate, $"provider_refund_status_{result.Status}", ct);
        }

        // Refund đã xác minh: transition dùng chung tự verify reference + money, nên worker phải đưa
        // đúng số tiền provider báo — thiếu/không khớp thì chuyển người xử lý, không gọi transition.
        var refundedMinor = result.AmountMinor;
        var providerCurrency = result.Currency;
        if (refundedMinor is not long amount || string.IsNullOrWhiteSpace(providerCurrency))
        {
            return await ParkRefundForManualReviewAsync(candidate, "refund_query_money_unverified", ct);
        }

        if (amount != candidate.AmountMinor)
        {
            return await ParkRefundForManualReviewAsync(candidate,
                $"refund_amount_mismatch expected={candidate.AmountMinor} provider={amount}", ct);
        }

        if (!string.Equals(providerCurrency, candidate.Currency, StringComparison.OrdinalIgnoreCase))
        {
            return await ParkRefundForManualReviewAsync(candidate,
                $"refund_currency_mismatch expected={candidate.Currency} provider={providerCurrency}", ct);
        }

        var settlement = await SettleRefundAsync(
            candidate.ExceptionId, candidate.ProviderRefundReference, amount, providerCurrency, ct);
        return settlement.Outcome switch
        {
            PaymentSettlementOutcome.Settled => ItemOutcome.Settled,
            PaymentSettlementOutcome.AlreadyResolved => ItemOutcome.Settled,
            _ => await ParkRefundForManualReviewAsync(candidate, settlement.Detail ?? settlement.Outcome.ToString(), ct)
        };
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
        CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settlement = scope.ServiceProvider.GetRequiredService<IPaymentSettlementService>();
        return await settlement.ApplyVerifiedRefundAsync(
            refundExceptionId, providerRefundReference, amountMinor, currency, "reconciliation", ct);
    }

    /// <summary>Provider trả lời nhưng chưa kết luận được: giữ nguyên trạng thái, ghi lịch retry + dấu vết.</summary>
    private async Task<ItemOutcome> DeferAsync(Guid attemptId, int attempts, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return ItemOutcome.Unresolved;
        // Item vừa được webhook/settlement giải quyết: không ghi đè bằng lịch retry hay cờ manual review.
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return ItemOutcome.Settled;
        if (attempt.ReconciliationAttempts != attempts + 1) return ItemOutcome.Unresolved;
        if (attempt.Status == PaymentStatus.Pending && attempt.ExpiresAt <= DateTime.UtcNow)
            attempt.Status = PaymentStatus.UnknownPendingReconciliation;

        var next = attempts + 1;
        attempt.ReconciliationAttempts = next;
        attempt.LastReconciledAt = DateTime.UtcNow;
        attempt.ReconciliationNote = Truncate(note, 500);

        if (next >= _options.EffectiveMaxAttempts)
        {
            attempt.RequiresManualReview = true;
            attempt.NextReconciliationAt = null;
            await EnsureManualReviewExceptionAsync(db, attempt, note, ct);
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Payment attempt {AttemptId} exhausted reconciliation ({Attempts}); parked for manual review: {Note}",
                attemptId, next, note);
            return ItemOutcome.ManualReview;
        }

        attempt.NextReconciliationAt = DateTime.UtcNow + _options.Backoff(next);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Payment attempt {AttemptId} reconciliation deferred (attempt {Attempts}, next {Next}): {Note}",
            attemptId, next, attempt.NextReconciliationAt, note);
        return ItemOutcome.Unresolved;
    }

    private async Task<ItemOutcome> DeferRefundAsync(RefundCandidate candidate, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null) return ItemOutcome.Unresolved;

        if (exception.Status != PaymentExceptionStatus.Pending) return ItemOutcome.Settled;
        if (exception.ReconciliationAttempts != candidate.ReconciliationAttempts + 1) return ItemOutcome.Unresolved;
        var next = candidate.ReconciliationAttempts + 1;
        exception.ReconciliationAttempts = next;
        exception.LastReconciledAt = DateTime.UtcNow;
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

        exception.NextReconciliationAt = DateTime.UtcNow + _options.Backoff(next);
        await db.SaveChangesAsync(ct);
        return ItemOutcome.Unresolved;
    }

    /// <summary>Provider xác nhận không có tiền và attempt vẫn Pending quá hạn → Expired (conditional update).</summary>
    private async Task<ItemOutcome> ExpireAsync(Guid attemptId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null || attempt.Status != PaymentStatus.Pending) return ItemOutcome.Unresolved;

        db.Entry(attempt).Property(x => x.Status).OriginalValue = PaymentStatus.Pending;
        attempt.Status = PaymentStatus.Expired;
        attempt.NextReconciliationAt = null;
        attempt.LastReconciledAt = DateTime.UtcNow;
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

    private async Task<ItemOutcome> ParkForManualReviewAsync(Guid attemptId, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, ct);
        if (attempt is null) return ItemOutcome.Unresolved;
        if (attempt.Status is PaymentStatus.Paid or PaymentStatus.Refunded) return ItemOutcome.Settled;

        attempt.RequiresManualReview = true;
        attempt.NextReconciliationAt = null;
        attempt.LastReconciledAt = DateTime.UtcNow;
        attempt.ReconciliationNote = Truncate(note, 500);
        await EnsureManualReviewExceptionAsync(db, attempt, note, ct);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Payment attempt {AttemptId} requires manual review: {Note}", attemptId, note);
        return ItemOutcome.ManualReview;
    }

    private async Task<ItemOutcome> ParkRefundForManualReviewAsync(RefundCandidate candidate, string note, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == candidate.ExceptionId, ct);
        if (exception is null) return ItemOutcome.Unresolved;

        exception.RequiresManualReview = true;
        exception.NextReconciliationAt = null;
        exception.LastReconciledAt = DateTime.UtcNow;
        exception.ReconciliationNote = Truncate(note, 500);
        await db.SaveChangesAsync(ct);
        logger.LogWarning("Refund {ExceptionId} requires manual review: {Note}", candidate.ExceptionId, note);
        return ItemOutcome.ManualReview;
    }

    /// <summary>Đưa item vào hàng chờ người xử lý qua model exception sẵn có (admin queue đọc được).</summary>
    private static async Task EnsureManualReviewExceptionAsync(
        PaymentDbContext db, PaymentAttempt attempt, string note, CancellationToken ct)
    {
        var exists = await db.PaymentExceptions.AnyAsync(
            x => x.PaymentAttemptId == attempt.Id && x.Type == PaymentExceptionTypes.PaymentRequiresManualReview, ct);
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
            CreatedAt = DateTime.UtcNow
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
