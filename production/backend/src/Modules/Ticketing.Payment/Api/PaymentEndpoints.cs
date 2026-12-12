using System.Text.Json;
using System.Data.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using Ticketing.Booking.Application.PaymentSettlement;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Identity;
using RequirePermissionAttribute = Ticketing.Identity.RequirePermissionAttribute;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Api;

/// <summary>
/// Payment API. Mọi transition tài chính (Paid/Refunded/late success) đi qua
/// <see cref="IPaymentSettlementService"/> để webhook, provider query và admin refund dùng chung
/// một invariant — không endpoint nào tự viết trạng thái hay tự phát outbox.
/// </summary>
public static class PaymentEndpoints
{
    private static readonly TimeSpan MinimumAttemptRemaining = TimeSpan.FromMinutes(3);
    private const int MaxPayPalWebhookBodyBytes = 64 * 1024;
    private const string PaymentReviewPermission = "financial.payments.review.global";
    private const string PaymentRefundPermission = "financial.payments.refund.global";

    public static IEndpointRouteBuilder MapPaymentEndpoints(
        this IEndpointRouteBuilder app, IConfiguration configuration)
    {
        if (configuration.GetValue<bool>("Payment:Vnpay:Enabled", false))
        {
            app.MapPost("/api/payments/attempts", CreateAttempt).RequireAuthorization();
            app.MapMethods("/api/payments/webhooks/vnpay/ipn", ["GET", "POST"], VnpayIpn);
        }
        app.MapGet("/api/payments/orders/{orderId:guid}/confirmation", GetOrderPaymentConfirmation).RequireAuthorization();
        app.MapPost("/api/payments/paypal/attempts", CreatePayPalAttempt).RequireAuthorization();
        app.MapPost("/api/payments/paypal/capture", CapturePayPalPayment).RequireAuthorization();
        app.MapPost("/api/payments/webhooks/paypal", PayPalWebhook)
            .WithName("PayPalWebhook")
            .RequireRateLimiting("paypal-webhook-ip");
        app.MapGet("/api/admin/payment-exceptions", ListExceptions)
            .RequireAuthorization()
            .RequireAuthorization("PrivilegedMfa")
            .RequireAuthorization("RequirePermission")
            .WithMetadata(new RequirePermissionAttribute(PaymentReviewPermission));
        app.MapPost("/api/admin/payment-exceptions/{id:guid}/reconcile", ReconcileManualReview)
            .RequireAuthorization()
            .RequireAuthorization("PrivilegedMfa")
            .RequireAuthorization("RequirePermission")
            .WithMetadata(new RequirePermissionAttribute(PaymentReviewPermission));
        app.MapPost("/api/admin/payment-exceptions/{id:guid}/acknowledgement", SetManualReviewAcknowledgement)
            .RequireAuthorization()
            .RequireAuthorization("PrivilegedMfa")
            .RequireAuthorization("RequirePermission")
            .WithMetadata(new RequirePermissionAttribute(PaymentReviewPermission));
        app.MapPost("/api/admin/payments/{id:guid}/refunds", Refund)
            .RequireAuthorization()
            .RequireAuthorization("PrivilegedMfa")
            .RequireAuthorization("RequirePermission")
            .WithMetadata(new RequirePermissionAttribute(PaymentRefundPermission));
        app.MapGet("/api/admin/payments/refunds/daily", DailyRefundReport)
            .RequireAuthorization()
            .RequireAuthorization("PrivilegedMfa")
            .RequireAuthorization("RequirePermission")
            .WithMetadata(new RequirePermissionAttribute(PaymentReviewPermission));
        return app;
    }

    // Only settled attempts establish the provider; redirect parameters and capture requests are not proof.
    private static async Task<IResult> GetOrderPaymentConfirmation(
        HttpContext http, Guid orderId, ICurrentUserContext currentUser,
        IBookingPaymentState bookingState, PaymentDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (currentUser.UserId is not Guid actor) return Results.Unauthorized();
        if (await bookingState.GetPaymentAttemptSnapshotAsync(orderId, actor, ct) is null)
            return Results.NotFound(new { error = "not_found" });
        var confirmation = await db.PaymentAttempts.AsNoTracking()
            .Where(attempt => attempt.OrderId == orderId && attempt.ActorId == actor
                && attempt.Status == PaymentStatus.Paid && attempt.PaidAt != null)
            .Select(attempt => new { paymentProvider = attempt.Provider })
            .SingleOrDefaultAsync(ct);
        return Results.Ok(new { paymentProvider = confirmation?.paymentProvider });
    }

    private static async Task<IResult> ListExceptions(
        int page, int pageSize, string? type, string? status, bool? requiresManualReview,
        bool? excludeAcknowledged,
        PaymentDbContext db, CancellationToken ct)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize == 0 ? 20 : pageSize, 1, 100);

        var query = from exception in db.PaymentExceptions.AsNoTracking()
                    join attempt in db.PaymentAttempts.AsNoTracking()
                        on exception.PaymentAttemptId equals attempt.Id
                    select new { exception, attempt };
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(x => x.exception.Type == type);
        if (requiresManualReview == true)
            query = query.Where(x => x.exception.RequiresManualReview
                || x.attempt.RequiresManualReview
                || x.exception.Type == PaymentExceptionTypes.PaymentRequiresManualReview);
        if (excludeAcknowledged == true)
            query = query.Where(x => x.exception.ManualReviewAcknowledgedAt == null);
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<PaymentExceptionStatus>(status, true, out var parsed))
                return Results.BadRequest(new { error = "invalid_status" });
            query = query.Where(x => x.exception.Status == parsed);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.exception.CreatedAt)
            .ThenByDescending(x => x.exception.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                exceptionId = x.exception.Id,
                paymentAttemptId = x.exception.PaymentAttemptId,
                orderId = x.attempt.OrderId,
                type = x.exception.Type,
                status = x.exception.Status.ToString(),
                reason = x.exception.Reason,
                amountMinor = x.exception.AmountMinor,
                actualAmountMinor = x.exception.ActualAmountMinor,
                actualCurrency = x.exception.ActualCurrency,
                provider = x.exception.Provider ?? x.attempt.Provider,
                createdBy = x.exception.CreatedBy,
                providerEventKey = x.exception.ProviderEventKey,
                currency = x.attempt.Currency,
                providerReference = x.exception.ProviderReference,
                providerRefundReference = x.exception.ProviderRefundReference,
                idempotencyKey = x.exception.IdempotencyKey,
                requiresManualReview = x.exception.RequiresManualReview,
                paymentAttemptRequiresManualReview = x.attempt.RequiresManualReview,
                paymentStatus = x.attempt.Status.ToString(),
                reconciliationAttempts = x.exception.ReconciliationAttempts,
                reconciliationNote = x.exception.ReconciliationNote,
                manualReviewAcknowledgedAt = x.exception.ManualReviewAcknowledgedAt,
                manualReviewAcknowledgedBy = x.exception.ManualReviewAcknowledgedBy,
                createdAt = x.exception.CreatedAt
            })
            .ToListAsync(ct);
        return Results.Ok(new { items, total, page, pageSize });
    }

    private static async Task<IResult> ReconcileManualReview(
        HttpContext http, Guid id, PaymentDbContext db, ICurrentUserContext user,
        IPaymentProvider provider, IPaymentSettlementService settlement,
        PaymentReconciliationOptions options, IAuditLogWriter audit, ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var row = await (from exception in db.PaymentExceptions.AsNoTracking()
                         join attempt in db.PaymentAttempts.AsNoTracking()
                             on exception.PaymentAttemptId equals attempt.Id
                         where exception.Id == id
                         select new { exception, attempt }).SingleOrDefaultAsync(ct);
        if (row is null) return Results.NotFound();
        if (row.exception.Status != PaymentExceptionStatus.Pending
            || !(row.exception.RequiresManualReview || row.attempt.RequiresManualReview
                || row.exception.Type == PaymentExceptionTypes.PaymentRequiresManualReview))
            return Results.Conflict(new { error = "payment_exception_not_in_manual_review" });
        if (row.exception.Type is not (PaymentExceptionTypes.PaymentRequiresManualReview
            or PaymentExceptionTypes.AmountMismatch))
            return Results.Conflict(new { error = "payment_exception_requires_refund_review" });
        if (!string.Equals(row.attempt.Provider, provider.ProviderName, StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { error = "payment_provider_query_unavailable" });

        PaymentProviderQueryResult result;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.ProviderTimeout);
            result = await provider.QueryPaymentAsync(row.attempt.ProviderReference, timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException
            or OperationCanceledException or InvalidOperationException or NotSupportedException)
        {
            loggerFactory.CreateLogger("Payment.ManualReview").LogWarning(ex,
                "Provider query failed during manual review for payment exception {ExceptionId}.", id);
            return Results.Json(new { error = "payment_provider_query_failed" }, statusCode: StatusCodes.Status502BadGateway);
        }

        if (!string.Equals(result.ProviderReference, row.attempt.ProviderReference, StringComparison.Ordinal))
            return Results.Conflict(new { error = "provider_reference_mismatch" });

        await audit.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), user.UserId, "payment.manual_review.provider_query", "payment_attempt",
            row.attempt.Id.ToString(),
            AuditMetadata.From(
                ("exceptionId", id.ToString()),
                ("provider", row.attempt.Provider),
                ("providerStatus", result.Status.ToString())),
            http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(),
            DateTimeOffset.UtcNow), ct);

        PaymentSettlementResult? applied = null;
        if (result.Status == PaymentProviderStatus.Succeeded)
        {
            applied = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
                row.attempt.Id, result.ProviderReference, null, result.TransactionReference,
                result.AmountMinor, result.Currency, "admin_manual_review"), ct);
        }
        else if (result.Status == PaymentProviderStatus.Failed
            && row.exception.Type == PaymentExceptionTypes.PaymentRequiresManualReview)
        {
            applied = await settlement.ApplyVerifiedPaymentFailureAsync(id, result.ProviderReference,
                "admin_manual_review", ct);
        }

        return Results.Ok(new
        {
            providerStatus = result.Status.ToString(),
            outcome = applied?.Outcome.ToString() ?? "StillRequiresReview",
            detail = applied?.Detail
        });
    }

    private static async Task<IResult> SetManualReviewAcknowledgement(
        HttpContext http, Guid id, ManualReviewAcknowledgementRequest request,
        PaymentDbContext db, ICurrentUserContext user, IAuditLogWriter audit, CancellationToken ct)
    {
        var exception = await db.PaymentExceptions.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (exception is null) return Results.NotFound();
        if (exception.Status != PaymentExceptionStatus.Pending
            || !(exception.RequiresManualReview
                || exception.Type == PaymentExceptionTypes.PaymentRequiresManualReview))
            return Results.Conflict(new { error = "payment_exception_not_in_manual_review" });

        var isAcknowledged = exception.ManualReviewAcknowledgedAt is not null;
        if (isAcknowledged == request.Acknowledged)
            return Results.Ok(new
            {
                acknowledged = isAcknowledged,
                acknowledgedAt = exception.ManualReviewAcknowledgedAt,
                acknowledgedBy = exception.ManualReviewAcknowledgedBy
            });

        var now = DateTime.UtcNow;
        exception.ManualReviewAcknowledgedAt = request.Acknowledged ? now : null;
        exception.ManualReviewAcknowledgedBy = request.Acknowledged ? user.UserId?.ToString() : null;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), user.UserId,
            request.Acknowledged ? "payment.manual_review.acknowledged" : "payment.manual_review.unacknowledged",
            "payment_exception", exception.Id.ToString(),
            AuditMetadata.From(("paymentAttemptId", exception.PaymentAttemptId.ToString())),
            http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString(), now), ct);

        return Results.Ok(new
        {
            acknowledged = request.Acknowledged,
            acknowledgedAt = exception.ManualReviewAcknowledgedAt,
            acknowledgedBy = exception.ManualReviewAcknowledgedBy
        });
    }

    private static async Task<IResult> DailyRefundReport(
        DateOnly date, PaymentDbContext db, CancellationToken ct)
    {
        var start = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = start.AddDays(1);
        var totals = await db.PaymentAttempts.AsNoTracking()
            .Where(attempt => attempt.Status == PaymentStatus.Refunded
                && attempt.RefundedAt >= start && attempt.RefundedAt < end)
            .GroupBy(attempt => attempt.Currency)
            .Select(group => new
            {
                currency = group.Key,
                refundCount = group.LongCount(),
                grossRefundedMinor = group.Sum(attempt => attempt.AmountMinor)
            })
            .OrderBy(row => row.currency)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            date = date.ToString("yyyy-MM-dd"),
            timeZone = "UTC",
            providerFeesIncluded = false,
            totals
        });
    }

    private static async Task<IResult> CreateAttempt(
        HttpContext http, PaymentDbContext db, IBookingPaymentState bookingState, VnpayAdapter vnpay,
        ICurrentUserContext user, CancellationToken ct)
    {
        if (user.UserId is not Guid actor) return Results.Unauthorized();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<CreateAttemptRequest>(
            http.Request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            cancellationToken: ct);
        if (request?.OrderId is not Guid orderId) return Results.BadRequest(new { error = "order_id_required" });

        // Replay chỉ hợp lệ khi cùng (actor, order, key) VÀ CÙNG PROVIDER. UNIQUE
        // (ActorId, OrderId, IdempotencyKey) không phân biệt provider nên một key chỉ dùng
        // được cho một provider; cùng key gửi tới cả hai route là vi phạm, không phải
        // replay. Không chặn thì VNPay sẽ dựng URL từ một ProviderReference không thuộc về
        // nó và trả cho buyer một link chết.
        var sameKey = await db.PaymentAttempts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
        if (sameKey is not null)
        {
            if (sameKey.Status == PaymentStatus.UnknownPendingReconciliation)
                return PaymentPendingReconciliation();
            if (IsProviderMismatch(sameKey, "VNPay"))
                return IdempotencyKeyProviderConflict(sameKey.Provider);
            if (!vnpay.SupportsCurrency(sameKey.Currency))
                return CurrencyNotSupported("VNPay", sameKey.Currency);
            if (!await RecheckPayableOrderAsync(db, bookingState, sameKey, ct))
                return Results.Conflict(new { error = "order_not_payable" });
            return Results.Ok(new
            {
                attemptId = sameKey.Id,
                redirectUrl = vnpay.CreateUrl(sameKey.ProviderReference, sameKey.AmountMinor, sameKey.Currency, orderId, sameKey.ExpiresAt)
            });
        }

        var order = await bookingState.GetPaymentAttemptSnapshotAsync(orderId, actor, ct);
        if (order is null) return Results.NotFound();
        if (await HasUnknownAttemptAsync(db, orderId, ct))
            return PaymentPendingReconciliation();
        var now = await DatabaseNowAsync(db, ct);
        if (!order.IsPendingPayment || order.ExpiresAt <= now)
            return Results.Conflict(new { error = "order_not_payable" });
        if (order.ExpiresAt - now < MinimumAttemptRemaining)
            return HoldExpiring();
        if (order.BuyerTotalMinor <= 0)
            return Results.Conflict(new { error = "payment_amount_not_positive" });

        // Provider phải hỗ trợ tiền tệ của order, chặn TRƯỚC khi ghi attempt. "Không hỗ
        // trợ" là lỗi CẤU HÌNH tất định — retry không bao giờ thành công, và để tới đó
        // mỗi lần bấm lại lại đốt một idempotency key cùng một dòng attempt rác. Cùng
        // contract với route PayPal để frontend chỉ cần một nhánh xử lý.
        if (!vnpay.SupportsCurrency(order.Currency))
            return CurrencyNotSupported("VNPay", order.Currency);
        // Attempt Pending còn hạn của bất kỳ provider nào đang giữ chỗ "một phiên mở trên
        // mỗi order". Báo kèm provider để UI nói đúng phiên nào đang treo (ví dụ buyer mở
        // PayPal rồi đổi sang VNPay) thay vì thông báo chung.
        var blocking = await db.PaymentAttempts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending
                && x.ExpiresAt > now, ct);
        if (blocking is not null)
            return Results.Conflict(new { error = "payment_attempt_active", provider = blocking.Provider });

        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.BuyerTotalMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = now
        };
        db.Add(attempt);
        db.ProviderFeeRecords.Add(new ProviderFeeRecord
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Currency = attempt.Currency,
            Status = ProviderFeeStatus.Unknown
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrent = await db.PaymentAttempts.AsNoTracking().FirstOrDefaultAsync(
                x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
            if (concurrent is not null)
            {
                if (IsProviderMismatch(concurrent, "VNPay"))
                    return IdempotencyKeyProviderConflict(concurrent.Provider);
                if (!vnpay.SupportsCurrency(concurrent.Currency))
                    return CurrencyNotSupported("VNPay", concurrent.Currency);
                if (!await RecheckPayableOrderAsync(db, bookingState, concurrent, ct))
                    return Results.Conflict(new { error = "order_not_payable" });
                return Results.Ok(new
                {
                    attemptId = concurrent.Id,
                    redirectUrl = vnpay.CreateUrl(concurrent.ProviderReference, concurrent.AmountMinor, concurrent.Currency, orderId, concurrent.ExpiresAt)
                });
            }
            // INSERT thua: attempt Pending của provider khác đã chiếm chỗ. Báo provider
            // thật thay vì trả attempt đó như thể là VNPay.
            var raced = await db.PaymentAttempts.AsNoTracking()
                .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
            if (await HasUnknownAttemptAsync(db, orderId, ct))
                return PaymentPendingReconciliation();
            return Results.Conflict(new { error = "payment_attempt_active", provider = raced?.Provider });
        }
        if (!await RecheckPayableOrderAsync(db, bookingState, attempt, ct))
            return Results.Conflict(new { error = "order_not_payable" });
        return Results.Created($"/api/payments/attempts/{attempt.Id}", new
        {
            attemptId = attempt.Id,
            redirectUrl = vnpay.CreateUrl(attempt.ProviderReference, attempt.AmountMinor, attempt.Currency, orderId, order.ExpiresAt)
        });
    }

    /// <summary>
    /// Provider không xử lý được currency của order. Mã `currency_not_supported` là ỔN
    /// ĐỊNH và dùng CHUNG cho mọi provider (PayPal, VNPay) để frontend chỉ cần một
    /// nhánh xử lý; kèm provider/currency để UI nói rõ cổng nào không dùng được.
    /// Trả trước khi tạo attempt: lỗi cấu hình tất định thì retry chỉ đốt thêm key rác.
    /// </summary>
    private static IResult HoldExpiring() => Results.Conflict(new
    {
        error = "hold_expiring",
        retryWithNewHold = true
    });

    private static async Task<DateTime> DatabaseNowAsync(PaymentDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return DateTime.UtcNow;
        return await db.Database.SqlQuery<DateTime>($"SELECT NOW() AS \"Value\"").SingleAsync(ct);
    }

    private static IResult CurrencyNotSupported(string provider, string currency) =>
        Results.Conflict(new
        {
            error = "currency_not_supported",
            provider,
            currency
        });

    private static async Task<IResult> CreatePayPalAttempt(
        HttpContext http, PaymentDbContext db, IBookingPaymentState bookingState, IPaymentProvider provider,
        ICurrentUserContext user, LinkGenerator links, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        // Module này không có type riêng để làm category (endpoint là static method), nên
        // đặt tên rõ để log grep được: "PayPal.CreateAttempt".
        var logger = loggerFactory.CreateLogger("PayPal.CreateAttempt");
        if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (user.UserId is not Guid actor) return Results.Unauthorized();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<CreateAttemptRequest>(http.Request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        if (request?.OrderId is not Guid orderId) return Results.BadRequest(new { error = "order_id_required" });
        // Một mốc thời gian cho cả request: đọc `now` nhiều lần giữa các nhánh có thể lệch
        // vài mili-giây, đủ để hết hạn giữa lúc kiểm tra và lúc trả lời.
        var now = await DatabaseNowAsync(db, ct);
        // Replay chỉ hợp lệ khi cùng (actor, order, key) VÀ cùng provider — lý do xem
        // `IsProviderMismatch`.
        var sameKey = await db.PaymentAttempts
            .FirstOrDefaultAsync(x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
        if (sameKey is not null)
            return IsProviderMismatch(sameKey, "PayPal")
                ? IdempotencyKeyProviderConflict(sameKey.Provider)
                : sameKey.Status == PaymentStatus.UnknownPendingReconciliation
                    ? PaymentPendingReconciliation()
                    : await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, sameKey, now, false, ct);
        var order = await bookingState.GetPaymentAttemptSnapshotAsync(orderId, actor, ct);
        if (order is null) return Results.NotFound();
        if (await HasUnknownAttemptAsync(db, orderId, ct))
            return PaymentPendingReconciliation();
        if (!order.IsPendingPayment || order.ExpiresAt <= now)
            return Results.Conflict(new { error = "order_not_payable" });
        if (order.ExpiresAt - now < MinimumAttemptRemaining)
            return HoldExpiring();
        if (order.BuyerTotalMinor <= 0)
            return Results.Conflict(new { error = "payment_amount_not_positive" });

        // Provider phải hỗ trợ tiền tệ của order. Không có VND ở PayPal: sandbox trả
        // `422 CURRENCY_NOT_SUPPORTED`, tức lỗi CẤU HÌNH tất định — retry vô ích, và
        // để tới đó thì mỗi lần bấm lại đều đốt một idempotency key cùng một dòng
        // attempt rác. Chặn ở đây, TRƯỚC khi tạo attempt.
        if (!provider.SupportsCurrency(order.Currency))
            return CurrencyNotSupported(provider.ProviderName, order.Currency);

        // Order đã có attempt Pending. Cùng buyer + PayPal thì tiếp tục/khôi phục đúng
        // checkout đó; provider khác hoặc buyer khác vẫn bị chặn.
        var pending = await db.PaymentAttempts
            .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
        if (pending is not null)
        {
            if (pending.ActorId == actor
                && string.Equals(pending.Provider, "PayPal", StringComparison.OrdinalIgnoreCase)
                && pending.ExpiresAt > now)
                return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, pending, now, false, ct);
            return Results.Conflict(new { error = "payment_attempt_active", provider = pending.Provider });
        }

        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.BuyerTotalMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = now
        };
        attempt.Provider = "PayPal";
        attempt.ProviderRequestId = $"checkout-{attempt.Id:N}";
        db.PaymentAttempts.Add(attempt);
        db.ProviderFeeRecords.Add(new ProviderFeeRecord
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Currency = attempt.Currency,
            Status = ProviderFeeStatus.Unknown
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrent = await db.PaymentAttempts.AsNoTracking().FirstOrDefaultAsync(
                x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
            if (concurrent is not null)
                return IsProviderMismatch(concurrent, "PayPal")
                    ? IdempotencyKeyProviderConflict(concurrent.Provider)
                    : concurrent.Status == PaymentStatus.UnknownPendingReconciliation
                        ? PaymentPendingReconciliation()
                    : AttemptResponse(concurrent, now);
            if (await HasUnknownAttemptAsync(db, orderId, ct))
                return PaymentPendingReconciliation();
            // INSERT thua cho một attempt Pending đã có sẵn. Cùng buyer + PayPal được
            // tiếp tục đúng checkout; provider khác hoặc buyer khác bị chặn rõ ràng.
            var raced = await db.PaymentAttempts.FirstOrDefaultAsync(
                x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
            if (raced is not null)
            {
                if (raced.ActorId == actor
                    && string.Equals(raced.Provider, "PayPal", StringComparison.OrdinalIgnoreCase)
                    && raced.ExpiresAt > now)
                    return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, raced, now, false, ct);
                return Results.Conflict(new { error = "payment_attempt_active", provider = raced.Provider });
            }
            return Results.Conflict(new { error = "payment_attempt_active" });
        }
        return await EnsurePayPalCheckoutAsync(http, db, bookingState, provider, links, logger, attempt, now, true, ct);
    }

    private static async Task<bool> RecheckPayableOrderAsync(PaymentDbContext db,
        IBookingPaymentState bookingState, PaymentAttempt attempt, CancellationToken ct)
    {
        if (attempt.Status != PaymentStatus.Pending) return false;
        var order = await bookingState.GetPaymentAttemptSnapshotAsync(attempt.OrderId, attempt.ActorId, ct);
        // A changed order is not proof that a provider did not capture payment. Leave
        // the attempt for reconciliation instead of falsely expiring a live checkout.
        return order is { IsPendingPayment: true } && order.ExpiresAt > await DatabaseNowAsync(db, ct);
    }

    private static async Task<IResult> EnsurePayPalCheckoutAsync(
        HttpContext http, PaymentDbContext db, IBookingPaymentState bookingState, IPaymentProvider provider, LinkGenerator links,
        ILogger logger, PaymentAttempt attempt, DateTime now, bool created, CancellationToken ct)
    {
        if (attempt.Status != PaymentStatus.Pending || attempt.ExpiresAt <= now)
            return AttemptResponse(attempt, now);

        if (!await RecheckPayableOrderAsync(db, bookingState, attempt, ct))
            return Results.Conflict(new { error = "order_not_payable" });

        if (!string.IsNullOrWhiteSpace(attempt.ProviderApprovalUrl))
            return AttemptResponse(attempt, now);

        // ProviderReference is initialized before the first network call and stays stable
        // until both the remote order ID and approval URL are saved atomically. PayPal uses
        // it as PayPal-Request-Id, so a retry after a lost response returns the same order.
        var requestId = attempt.ProviderRequestId;
        if (string.IsNullOrWhiteSpace(requestId))
            return Results.Conflict(new
            {
                error = "approval_url_unavailable", attemptId = attempt.Id,
                status = attempt.Status.ToString()
            });
        var webhookUrl = links.GetUriByName(http, "PayPalWebhook") ?? "/api/payments/webhooks/paypal";
        PaymentProviderCheckoutResult checkout;
        try
        {
            checkout = await provider.CreateCheckoutAsync(new PaymentProviderCreateRequest(
                attempt.Id, attempt.OrderId, requestId, attempt.AmountMinor, attempt.Currency,
                "", webhookUrl, requestId), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or InvalidOperationException or JsonException)
        {
            logger.LogWarning(ex,
                "PayPal checkout creation outcome is unknown for attempt {AttemptId} order {OrderId}: {Reason}",
                attempt.Id, attempt.OrderId, ex.Message);
            // Keep the Pending row and request ID. The provider may have accepted the POST;
            // the buyer's next request must replay the same key, not create another order.
            using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await db.Entry(attempt).ReloadAsync(cleanupTimeout.Token);
                if (attempt.Status == PaymentStatus.Pending)
                {
                    attempt.ReconciliationNote = "checkout_creation_outcome_unknown";
                    await db.SaveChangesAsync(cleanupTimeout.Token);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // A verified transition won the row; never overwrite financial state.
            }
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }

        await db.Entry(attempt).ReloadAsync(ct);
        if (attempt.Status != PaymentStatus.Pending || attempt.ExpiresAt <= now)
            return AttemptResponse(attempt, now);
        if (!string.IsNullOrWhiteSpace(attempt.ProviderApprovalUrl))
            return AttemptResponse(attempt, now);

        attempt.ProviderReference = checkout.ProviderReference;
        attempt.ProviderApprovalUrl = checkout.RedirectUrl;
        attempt.ReconciliationNote = null;
        await db.SaveChangesAsync(ct);
        var body = new
        {
            attemptId = attempt.Id, provider = provider.ProviderName,
            providerReference = attempt.ProviderReference, status = attempt.Status.ToString(),
            redirectUrl = checkout.RedirectUrl
        };
        return created
            ? Results.Created($"/api/payments/paypal/attempts/{attempt.Id}", body)
            : Results.Ok(body);
    }

    /// <summary>
    /// Attempt tìm được theo key nhưng thuộc provider KHÁC. Đây KHÔNG phải replay.
    ///
    /// Unique index <c>(ActorId, OrderId, IdempotencyKey)</c> không phân biệt provider, nên
    /// một key chỉ dùng được cho một provider. Nếu route này render attempt đó như của
    /// mình thì: route PayPal trả <c>attemptId</c>/<c>status</c> của provider khác (và báo
    /// nhầm <c>approval_url_unavailable</c>), còn route VNPay dựng URL từ một
    /// <c>ProviderReference</c> không thuộc về nó — tức trả cho buyer một link chết.
    /// </summary>
    private static bool IsProviderMismatch(PaymentAttempt attempt, string provider) =>
        !string.Equals(attempt.Provider, provider, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 409 khi key đã bị dùng cho provider khác. Cờ <c>retryWithNewIdempotencyKey</c> đúng
    /// nghĩa ở đây: gửi lại y hệt key vẫn hỏng, client phải sinh key mới (khi đó sẽ gặp
    /// <c>payment_attempt_active</c> nếu provider kia còn phiên mở — cũng là câu trả lời
    /// đúng cho tình huống đó).
    /// </summary>
    private static IResult IdempotencyKeyProviderConflict(string otherProvider) =>
        Results.Conflict(new
        {
            error = "idempotency_key_provider_mismatch",
            provider = otherProvider,
            retryWithNewIdempotencyKey = true
        });

    private static IResult PaymentPendingReconciliation() => Results.Conflict(new
    {
        error = "payment_pending_reconciliation"
    });

    private static Task<bool> HasUnknownAttemptAsync(PaymentDbContext db, Guid orderId, CancellationToken ct) =>
        db.PaymentAttempts.AsNoTracking().AnyAsync(
            x => x.OrderId == orderId && x.Status == PaymentStatus.UnknownPendingReconciliation, ct);

    /// <summary>
    /// Quyết định khi order ĐÃ có attempt Pending. Unique index
    /// <c>IX_payment_attempts_OrderId_Pending</c> (UNIQUE trên <c>OrderId</c>, lọc
    /// <c>Status = 'Pending'</c>) bảo đảm mỗi order có TỐI ĐA MỘT attempt Pending, bất kể
    /// provider — nên một truy vấn là đủ và không có trường hợp mơ hồ.
    ///
    ///   - Attempt PayPal của CHÍNH buyer và còn hạn → trả lại đúng approval đã lưu (tiếp tục
    ///     phiên đó, không tạo attempt/checkout mới, không đổi amount).
    ///   - Mọi trường hợp còn lại → <c>409 payment_attempt_active</c> kèm provider đang chặn.
    ///     Đặc biệt KHÔNG đưa attempt của provider KHÁC vào <see cref="AttemptResponse"/>:
    ///     nó không có approval URL của PayPal nên buyer sẽ nhận
    ///     <c>approval_url_unavailable</c> — sai nguyên nhân, và tệ hơn là che mất việc
    ///     phiên của provider kia vẫn đang mở.
    ///
    /// Trả <c>null</c> nghĩa là order chưa có attempt Pending nào ⇒ được phép tạo attempt mới.
    /// Owner scoping nằm trong điều kiện của <see cref="AttemptResponse"/> path: URL chỉ đi ra
    /// khi chính actor đã được xác nhận là chủ order (đã kiểm ở trên) VÀ là chủ attempt.
    /// </summary>
    /// <summary>
    /// Contract chung cho mọi nhánh "trả lại attempt PayPal đã có" (replay cùng key, key mới
    /// khi còn attempt Pending, và race khi INSERT thua):
    ///   - Attempt còn dùng được + đã lưu approval URL → 200 kèm `redirectUrl` để buyer tiếp tục
    ///     đúng PayPal approval đó. KHÔNG gọi provider, không tạo checkout/attempt mới.
    ///   - Attempt cũ còn dùng được nhưng không có URL lẫn request key bền vững → 409
    ///     `approval_url_unavailable`. Tuyệt đối không bịa URL hoặc tạo checkout bằng key khác.
    ///   - Attempt đã hết hạn / đã thanh toán / đã hoàn tiền → 200 với `redirectUrl: null`:
    ///     buyer cần xem trạng thái đơn, không được đẩy lại vào một approval không còn hiệu lực.
    /// </summary>
    private static IResult AttemptResponse(PaymentAttempt attempt, DateTime now)
    {
        if (attempt.Status == PaymentStatus.Pending && attempt.ExpiresAt > now)
        {
            return string.IsNullOrWhiteSpace(attempt.ProviderApprovalUrl)
                ? Results.Conflict(new
                {
                    error = "approval_url_unavailable", attemptId = attempt.Id,
                    status = attempt.Status.ToString()
                })
                : Results.Ok(new
                {
                    attemptId = attempt.Id, provider = attempt.Provider,
                    providerReference = attempt.ProviderReference,
                    status = attempt.Status.ToString(), redirectUrl = attempt.ProviderApprovalUrl
                });
        }

        return Results.Ok(new
        {
            attemptId = attempt.Id, provider = attempt.Provider,
            providerReference = attempt.ProviderReference, status = attempt.Status.ToString(),
            redirectUrl = (string?)null
        });
    }

    private static async Task<IResult> PayPalWebhook(
        HttpContext http, PaymentDbContext db, IPaymentProvider provider,
        IPaymentSettlementService settlement, IOptions<PayPalOptions> options,
        ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (http.Request.ContentLength > MaxPayPalWebhookBodyBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        byte[] body;
        await using (var buffer = new MemoryStream())
        {
            var chunk = new byte[8192];
            while (true)
            {
                var read = await http.Request.Body.ReadAsync(chunk, ct);
                if (read == 0) break;
                if (buffer.Length + read > MaxPayPalWebhookBodyBytes)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
            }
            body = buffer.ToArray();
        }

        string rawBody;
        try { rawBody = new System.Text.UTF8Encoding(false, true).GetString(body); }
        catch (System.Text.DecoderFallbackException)
        {
            return Results.BadRequest(new { error = "invalid_paypal_webhook" });
        }

        var headers = http.Request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        if (!IsValidPayPalWebhookEnvelope(rawBody) || !HasValidPayPalWebhookHeaders(headers, options.Value))
            return Results.BadRequest(new { error = "invalid_paypal_webhook" });
        if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        PaymentProviderWebhookResult? webhook;
        try
        {
            webhook = await provider.VerifyWebhookAsync(new PaymentProviderWebhookRequest(headers, rawBody), ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or FormatException)
        {
            return Results.BadRequest(new { error = "invalid_paypal_webhook" });
        }

        if (webhook is null) return Results.BadRequest(new { error = "invalid_paypal_signature" });
        if (string.IsNullOrWhiteSpace(webhook.ProviderEventKey) || webhook.ProviderEventKey.Length > 255
            || string.IsNullOrWhiteSpace(webhook.EventType))
            return Results.BadRequest(new { error = "invalid_paypal_webhook" });

        var logger = loggerFactory.CreateLogger("PayPal.Webhook");
        var attempt = await FindPayPalAttemptAsync(db, webhook, ct);
        if (webhook.EventType == "PAYMENT.CAPTURE.COMPLETED")
        {
            if (attempt is null)
            {
                await PersistVerifiedPayPalEventAsync(db, webhook, null, null, ct);
                logger.LogError("Verified PayPal capture event {EventKey} has no matching payment attempt for provider reference {ProviderReference} and transaction {TransactionReference}.",
                    webhook.ProviderEventKey, webhook.ProviderReference, webhook.TransactionReference);
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }
            if (webhook.Status != PaymentProviderStatus.Succeeded)
                return Results.BadRequest(new { error = "invalid_paypal_webhook" });

            var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
                attempt.Id, webhook.ProviderReference, $"paypal:{webhook.ProviderEventKey}",
                webhook.TransactionReference, webhook.AmountMinor, webhook.Currency,
                Source: "paypal_webhook", ProviderEventType: webhook.EventType), ct);
            return PayPalSettlementResponse(result);
        }

        var reviewType = PayPalReviewType(webhook.EventType);
        await PersistVerifiedPayPalEventAsync(db, webhook, attempt, reviewType, ct);

        if (webhook.EventType == "CHECKOUT.ORDER.APPROVED")
        {
            if (attempt is null)
            {
                logger.LogError("Verified PayPal approval event {EventKey} has no matching payment attempt for provider reference {ProviderReference}.",
                    webhook.ProviderEventKey, webhook.ProviderReference);
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }
            return await CaptureApprovedPayPalOrderAsync(db, provider, settlement, attempt, webhook, logger, ct);
        }

        if (reviewType is not null && attempt is not null)
            return Results.Ok(new { status = "manual_review" });

        if (attempt is null)
        {
            logger.LogError("Verified PayPal webhook event {EventKey} ({EventType}) has no matching payment attempt; it was retained and will be retried.",
                webhook.ProviderEventKey, webhook.EventType);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (reviewType is null)
            logger.LogInformation("Verified PayPal event {EventKey} ({EventType}) was retained without a payment state change.",
                webhook.ProviderEventKey, webhook.EventType);
        return Results.Ok(new { status = "stored" });
    }

    private static bool IsValidPayPalWebhookEnvelope(string rawBody)
    {
        try
        {
            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && !string.IsNullOrWhiteSpace(root.TryGetProperty("id", out var id) ? id.GetString() : null)
                && !string.IsNullOrWhiteSpace(root.TryGetProperty("event_type", out var type) ? type.GetString() : null)
                && root.TryGetProperty("resource", out var resource)
                && resource.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }

    private static bool HasValidPayPalWebhookHeaders(
        IReadOnlyDictionary<string, string> headers, PayPalOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.WebhookId)) return false;
        foreach (var name in new[]
        {
            "PAYPAL-AUTH-ALGO", "PAYPAL-TRANSMISSION-ID", "PAYPAL-TRANSMISSION-SIG",
            "PAYPAL-TRANSMISSION-TIME", "PAYPAL-CERT-URL"
        })
            if (!headers.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value)) return false;

        var cert = headers["PAYPAL-CERT-URL"];
        if (!Uri.TryCreate(cert, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !(uri.Host.Equals("paypal.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".paypal.com", StringComparison.OrdinalIgnoreCase))
            || !uri.AbsolutePath.StartsWith("/v1/notifications/certs/", StringComparison.OrdinalIgnoreCase))
            return false;

        return DateTimeOffset.TryParse(headers["PAYPAL-TRANSMISSION-TIME"],
                   System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                   out var sentAt)
            && (DateTimeOffset.UtcNow - sentAt).Duration() <= TimeSpan.FromMinutes(5);
    }

    private static async Task<PaymentAttempt?> FindPayPalAttemptAsync(
        PaymentDbContext db, PaymentProviderWebhookResult webhook, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(webhook.ProviderReference))
        {
            var byOrder = await db.PaymentAttempts.FirstOrDefaultAsync(
                x => x.Provider == "PayPal" && x.ProviderReference == webhook.ProviderReference, ct);
            if (byOrder is not null) return byOrder;
        }
        if (string.IsNullOrWhiteSpace(webhook.TransactionReference)) return null;
        return await db.PaymentAttempts.FirstOrDefaultAsync(
            x => x.Provider == "PayPal" && x.ProviderTransactionReference == webhook.TransactionReference, ct);
    }

    private static string? PayPalReviewType(string eventType) => eventType switch
    {
        "PAYMENT.CAPTURE.DENIED" => PaymentExceptionTypes.PaymentRequiresManualReview,
        "PAYMENT.CAPTURE.REVERSED" or "PAYMENT.CAPTURE.REFUNDED"
            or "CHECKOUT.PAYMENT-APPROVAL.REVERSED" => PaymentExceptionTypes.ProviderReversedOrRefundedExternally,
        "CUSTOMER.DISPUTE.CREATED" or "CUSTOMER.DISPUTE.UPDATED"
            or "CUSTOMER.DISPUTE.RESOLVED" => PaymentExceptionTypes.ProviderDispute,
        _ => null
    };

    private static async Task<bool> PersistVerifiedPayPalEventAsync(
        PaymentDbContext db, PaymentProviderWebhookResult webhook, PaymentAttempt? attempt,
        string? reviewType, CancellationToken ct)
    {
        var eventKey = $"paypal:{webhook.ProviderEventKey}";
        if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == eventKey, ct)) return false;

        db.ProviderEvents.Add(new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = eventKey,
            ProviderReference = webhook.ProviderReference,
            EventType = webhook.EventType, PaymentAttemptId = attempt?.Id,
            ResponseJson = JsonSerializer.Serialize(new
            {
                eventType = webhook.EventType, providerReference = webhook.ProviderReference,
                transactionReference = webhook.TransactionReference, amountMinor = webhook.AmountMinor,
                currency = webhook.Currency, status = webhook.Status.ToString()
            }),
            CreatedAt = DateTime.UtcNow
        });

        if (reviewType is not null && attempt is not null)
        {
            var exception = await db.PaymentExceptions.FirstOrDefaultAsync(
                x => x.PaymentAttemptId == attempt.Id && x.Type == reviewType, ct);
            if (exception is null)
            {
                exception = new PaymentException
                {
                    Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = reviewType,
                    Provider = "PayPal", ProviderReference = webhook.ProviderReference,
                    AmountMinor = attempt.AmountMinor, Status = PaymentExceptionStatus.Pending,
                    CreatedAt = DateTime.UtcNow
                };
                db.PaymentExceptions.Add(exception);
            }
            exception.ProviderEventKey = eventKey;
            exception.ActualAmountMinor = webhook.AmountMinor;
            exception.ActualCurrency = webhook.Currency;
            exception.Reason = $"provider_event:{webhook.EventType}";
            exception.RequiresManualReview = true;
            exception.ReconciliationNote = "provider_event_requires_operator_review";
            attempt.RequiresManualReview = true;
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.ProviderEvents.AnyAsync(x => x.ProviderEventKey == eventKey, ct)) return false;
            throw;
        }
    }

    private static async Task<IResult> CaptureApprovedPayPalOrderAsync(
        PaymentDbContext db, IPaymentProvider provider, IPaymentSettlementService settlement,
        PaymentAttempt attempt, PaymentProviderWebhookResult webhook, ILogger logger, CancellationToken ct)
    {
        if (attempt.Status == PaymentStatus.Paid)
            return Results.Ok(new { status = "already_paid" });

        PaymentProviderCaptureResult capture;
        try { capture = await provider.CapturePaymentAsync(webhook.ProviderReference, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_capture_outcome_unknown");
            logger.LogWarning(ex, "PayPal capture outcome is unknown for approved attempt {AttemptId}.", attempt.Id);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (capture.Status != PaymentProviderStatus.Succeeded)
            return Results.Ok(new { status = "capture_pending" });

        PaymentProviderQueryResult query;
        try { query = await provider.QueryPaymentAsync(webhook.ProviderReference, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_capture_query_unknown");
            logger.LogWarning(ex, "PayPal capture was accepted but could not be verified for attempt {AttemptId}.", attempt.Id);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (!string.Equals(query.ProviderReference, webhook.ProviderReference, StringComparison.Ordinal))
        {
            await MarkPaymentUnknownAsync(db, attempt.Id, "approved_webhook_provider_reference_mismatch");
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }
        if (query.Status != PaymentProviderStatus.Succeeded)
            return Results.Ok(new { status = "capture_pending" });

        var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attempt.Id, query.ProviderReference, null, query.TransactionReference,
            query.AmountMinor, query.Currency, Source: "paypal_approved_webhook_capture"), ct);
        return PayPalSettlementResponse(result);
    }

    private static async Task MarkPaymentUnknownAsync(PaymentDbContext db, Guid attemptId, string note)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == attemptId, timeout.Token);
        if (attempt is null || attempt.Status != PaymentStatus.Pending) return;
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        attempt.ReconciliationNote = note;
        attempt.NextReconciliationAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(timeout.Token); }
        catch (DbUpdateConcurrencyException) { /* Another verified event completed the attempt. */ }
    }

    private static IResult PayPalSettlementResponse(PaymentSettlementResult result) => result.Outcome switch
    {
        PaymentSettlementOutcome.Settled => Results.Ok(new { status = "processed" }),
        PaymentSettlementOutcome.LateSuccessRefundPending => Results.Ok(new { status = "late_success_refund_pending" }),
        PaymentSettlementOutcome.Duplicate => Results.Ok(new { status = "duplicate" }),
        PaymentSettlementOutcome.AlreadyResolved => Results.Ok(new { status = "acknowledged" }),
        PaymentSettlementOutcome.AmountMismatch => Results.BadRequest(new { error = "paypal_amount_mismatch" }),
        PaymentSettlementOutcome.ReferenceMismatch => Results.BadRequest(new { error = "paypal_reference_mismatch" }),
        PaymentSettlementOutcome.InventoryUnavailable => Results.StatusCode(StatusCodes.Status500InternalServerError),
        _ => Results.Ok(new { status = "ignored" })
    };

    private static async Task<IResult> CapturePayPalPayment(
        PaymentDbContext db, IPaymentProvider provider, ICurrentUserContext user,
        CapturePayPalRequest request, CancellationToken ct)
    {
        if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (user.UserId is not Guid actor || string.IsNullOrWhiteSpace(request.OrderToken))
            return Results.BadRequest(new { error = "order_token_required" });

        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(
            x => x.ActorId == actor && x.Provider == "PayPal" && x.ProviderReference == request.OrderToken, ct);
        if (attempt is null) return Results.NotFound();
        if (attempt.Status == PaymentStatus.Paid)
            return Results.Ok(new { status = "already_paid" });

        // Capture chỉ là bước provider-side; Paid vẫn chỉ được ghi từ webhook/provider query đã xác minh.
        PaymentProviderCaptureResult capture;
        try { capture = await provider.CapturePaymentAsync(attempt.ProviderReference, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
        {
            // HTTP timeout/cancellation is not proof that PayPal did not capture.
            using var persistTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await db.Entry(attempt).ReloadAsync(persistTimeout.Token);
            if (attempt.Status == PaymentStatus.Pending)
            {
                attempt.Status = PaymentStatus.UnknownPendingReconciliation;
                attempt.ReconciliationNote = "capture_outcome_unknown";
                attempt.NextReconciliationAt = DateTime.UtcNow;
                try { await db.SaveChangesAsync(persistTimeout.Token); }
                catch (DbUpdateConcurrencyException) { /* Verified webhook won; never overwrite it. */ }
            }
            return Results.Accepted(value: new { status = "UnknownPendingReconciliation" });
        }
        return Results.Ok(new
        {
            status = capture.Status.ToString(),
            transactionReference = capture.TransactionReference
        });
    }

    private sealed record CapturePayPalRequest(string OrderToken);

    private static async Task<IResult> VnpayIpn(
        HttpContext http, PaymentDbContext db, IPaymentSettlementService settlement, VnpayAdapter vnpay,
        ICrossModuleUnitOfWork uow, CancellationToken ct)
    {
        var values = http.Request.Query.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);
        if (!vnpay.Verify(values)) return Results.Json(new { RspCode = "97", Message = "Invalid signature" });
        if (!values.TryGetValue("vnp_TxnRef", out var reference)
            || !values.TryGetValue("vnp_Amount", out var rawAmount))
            return Results.Json(new { RspCode = "01", Message = "Missing data" });

        var attempt = await db.PaymentAttempts.AsNoTracking().FirstOrDefaultAsync(
            x => x.ProviderReference == reference, ct);
        if (attempt is null || values.GetValueOrDefault("vnp_TmnCode") != vnpay.MerchantCode)
            return Results.Json(new { RspCode = "01", Message = "Order not found" });
        if (!long.TryParse(rawAmount, out var providerAmount)
            || providerAmount != checked(attempt.AmountMinor * 100)
            || values.GetValueOrDefault("vnp_CurrCode") != attempt.Currency)
            return Results.Json(new { RspCode = "04", Message = "Invalid amount" });

        var eventKey = $"{reference}:{values.GetValueOrDefault("vnp_TransactionNo")}:{values.GetValueOrDefault("vnp_ResponseCode")}";
        if (values.GetValueOrDefault("vnp_ResponseCode") != "00")
        {
            // Provider báo giao dịch không thành công: ACK để không bị retry vô hạn, ghi dấu event,
            // KHÔNG đổi state (attempt hết hạn do expiry/reconciliation xử lý).
            return await AcknowledgeIgnoredIpnAsync(db, uow, eventKey, reference, ct);
        }

        // Amount/currency đã verify theo đơn vị provider (x100) ở trên → chuyển tiếp giá trị ĐÃ VERIFY
        // (theo đơn vị minor của hệ thống), không truyền null vì settlement yêu cầu tiền phải xác minh được.
        var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attempt.Id,
            reference,
            eventKey,
            values.GetValueOrDefault("vnp_TransactionNo"),
            attempt.AmountMinor,
            attempt.Currency,
            Source: "vnpay_ipn"), ct);

        return result.Outcome switch
        {
            PaymentSettlementOutcome.AmountMismatch => Results.Json(new { RspCode = "04", Message = "Invalid amount" }),
            PaymentSettlementOutcome.InventoryUnavailable => Results.Json(new { RspCode = "99", Message = "Unknown error" }),
            PaymentSettlementOutcome.NotFound => Results.Json(new { RspCode = "01", Message = "Order not found" }),
            _ => Results.Json(new { RspCode = "00", Message = "Confirm Success" })
        };
    }

    /// <summary>Ghi dấu IPN không thành công trong một transaction rồi ACK; không đổi trạng thái tài chính.</summary>
    private static async Task<IResult> AcknowledgeIgnoredIpnAsync(
        PaymentDbContext db, ICrossModuleUnitOfWork uow, string eventKey, string reference, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new { RspCode = "00", Message = "Confirm Success" });
        await uow.BeginAsync(ct);
        uow.Enlist(db);
        var existing = await db.ProviderEvents.SingleOrDefaultAsync(x => x.ProviderEventKey == eventKey, ct);
        if (existing is not null)
        {
            await uow.RollbackAsync(ct);
            return Results.Content(existing.ResponseJson.Length == 0 ? json : existing.ResponseJson, "application/json");
        }

        db.ProviderEvents.Add(new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = eventKey, ProviderReference = reference,
            ResponseJson = json, CreatedAt = DateTime.UtcNow
        });
        try
        {
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await uow.RollbackAsync(ct);
        }

        return Results.Content(json, "application/json");
    }

    private static async Task<IResult> Refund(
        HttpContext http, Guid id, PaymentDbContext db, ICurrentUserContext user,
        IBookingPaymentState bookingState, ICrossModuleUnitOfWork uow,
        IPaymentProvider provider, IPaymentSettlementService settlement,
        IOrderAcceptedTicketLookup acceptedTickets, IAuditLogWriter audit,
        IOutboxRepository outbox, PaymentReconciliationOptions reconciliationOptions, ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Payment.Refund");
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<RefundRequest>(http.Request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        if (string.IsNullOrWhiteSpace(request?.Reason))
            return Results.BadRequest(new { error = "refund_reason_required" });
        if (!Enum.TryParse<PaymentRefundReason>(request.RefundReason, true, out var refundReason)
            || !Enum.IsDefined(refundReason))
            return Results.BadRequest(new { error = "refund_reason_category_required" });
        var reason = request.Reason.Trim();
        var overrideReason = request.OverrideReason?.Trim();
        if (request.OverrideCheckedIn && string.IsNullOrWhiteSpace(overrideReason))
            return Results.BadRequest(new { error = "refund_override_reason_required" });
        if (overrideReason?.Length > 1000)
            return Results.BadRequest(new { error = "refund_override_reason_too_long" });

        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (attempt is null) return Results.NotFound();
        var refundProtection = await bookingState.GetRefundProtectionAsync(attempt.OrderId, ct);
        if (refundProtection is null) return Results.NotFound();
        if (refundProtection.IsPayoutConfirmed)
            return Results.Conflict(new { error = "payout_confirmed_refund_blocked" });

        // Replay theo Idempotency-Key của caller: trả nguyên kết quả cũ, KHÔNG gọi provider lần nữa.
        var replay = await db.PaymentExceptions.AsNoTracking().SingleOrDefaultAsync(
            x => x.PaymentAttemptId == id && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation
                && x.IdempotencyKey == key, ct);
        if (replay is not null) return RefundAccepted(id, attempt.Status, replay.Id, replay.RequiresManualReview);

        if (attempt.Status is not (PaymentStatus.Paid or PaymentStatus.UnknownPendingReconciliation))
            return Results.Conflict(new { error = "payment_not_refundable" });
        if (!string.Equals(attempt.Provider, provider.ProviderName, StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { error = "refund_provider_not_supported" });

        var checkedInTicketIds = await acceptedTickets.GetAcceptedTicketIdsAsync(attempt.OrderId, ct);
        if (checkedInTicketIds.Count > 0 && !request.OverrideCheckedIn)
            return Results.Conflict(new
            {
                error = "order_has_checked_in_tickets",
                checkedInTicketCount = checkedInTicketIds.Count,
                overrideRequired = true
            });

        if (checkedInTicketIds.Count > 0)
        {
            await audit.WriteAsync(new AuditLogEntry(
                Guid.NewGuid(),
                user.UserId,
                "payment.refund.checked_in_override",
                "order",
                attempt.OrderId.ToString(),
                AuditMetadata.From(
                    ("paymentAttemptId", attempt.Id.ToString()),
                    ("checkedInTicketCount", checkedInTicketIds.Count),
                    ("overrideReason", overrideReason)),
                http.Connection.RemoteIpAddress?.ToString(),
                http.Request.Headers.UserAgent.ToString(),
                DateTimeOffset.UtcNow), ct);
        }

        // Lock payment and Booking-owned order together so payout confirmation cannot pass the request.
        var useUnitOfWork = db.Database.IsRelational();
        var originalPaymentConnection = useUnitOfWork ? db.Database.GetDbConnection() : null;
        void RestorePaymentConnection()
        {
            if (originalPaymentConnection is null) return;
            db.Database.UseTransaction((DbTransaction?)null);
            uow.Connection?.Close();
            db.Database.SetDbConnection(originalPaymentConnection, contextOwnsConnection: false);
        }
        var createdAt = DateTime.UtcNow;
        if (useUnitOfWork)
        {
            createdAt = await uow.BeginAsync(ct);
            uow.Enlist(db);
            var connection = uow.Connection!;
            var transaction = uow.Transaction!;
            createdAt = await DatabaseNowAsync(db, ct);
            await LockAsync(connection, transaction, """SELECT "Id" FROM "payment_attempts" WHERE "Id" = @id FOR UPDATE""", id, ct);
            await db.Entry(attempt).ReloadAsync(ct);
        }

        var lockedOrder = await bookingState.LockOrderForRefundRequestAsync(attempt.OrderId, ct);
        if (lockedOrder is null)
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            return Results.NotFound();
        }
        if (lockedOrder.IsPayoutConfirmed)
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            return Results.Conflict(new { error = "payout_confirmed_refund_blocked" });
        }

        // Unique (PaymentAttemptId, Type) chọn đúng MỘT logical refund cho mỗi payment:
        // caller dùng key khác cũng không tạo refund thứ hai và không gọi provider lần hai.
        var existingRefund = await db.PaymentExceptions.AsNoTracking().SingleOrDefaultAsync(
            x => x.PaymentAttemptId == id && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);
        if (existingRefund is not null)
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            return RefundAccepted(id, attempt.Status, existingRefund.Id, existingRefund.RequiresManualReview);
        }
        if (attempt.Status is not (PaymentStatus.Paid or PaymentStatus.UnknownPendingReconciliation))
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            return Results.Conflict(new { error = "payment_not_refundable" });
        }
        if (!string.Equals(attempt.Provider, provider.ProviderName, StringComparison.OrdinalIgnoreCase))
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            return Results.Conflict(new { error = "refund_provider_not_supported" });
        }

        var exceptionId = Guid.NewGuid();
        var providerRequestId = $"refund-{exceptionId:N}";
        var exception = new PaymentException
        {
            Id = exceptionId, PaymentAttemptId = attempt.Id, Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
            IdempotencyKey = key, ProviderRequestId = providerRequestId, Reason = reason, AmountMinor = attempt.AmountMinor,
            RefundReason = refundReason,
            ProviderReference = attempt.ProviderReference, Status = PaymentExceptionStatus.Pending,
            CreatedAt = createdAt, CreatedBy = user.UserId?.ToString()
        };
        attempt.RefundReason = refundReason;
        await bookingState.TryMarkRefundPendingAsync(attempt.OrderId, ct);
        db.PaymentExceptions.Add(exception);
        try
        {
            await db.SaveChangesAsync(ct);
            var refundRequested = new
            {
                exceptionId = exception.Id,
                attemptId = attempt.Id,
                orderId = attempt.OrderId,
                amountMinor = attempt.AmountMinor,
                currency = attempt.Currency,
                reason
            };
            if (!useUnitOfWork)
            {
                await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.refund_requested",
                    refundRequested, ct);
            }
            else
            {
                await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.refund_requested",
                    refundRequested,
                    uow.Connection!, uow.Transaction!, ct);
                await uow.CommitAsync(ct);
                RestorePaymentConnection();
            }
        }
        catch (DbUpdateException)
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            db.ChangeTracker.Clear();
            var winner = await db.PaymentExceptions.AsNoTracking().SingleOrDefaultAsync(
                x => x.PaymentAttemptId == id && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);
            if (winner is null) throw;
            var current = await db.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            return RefundAccepted(id, current.Status, winner.Id, winner.RequiresManualReview);
        }
        catch
        {
            if (useUnitOfWork)
            {
                await uow.RollbackAsync(ct);
                RestorePaymentConnection();
            }
            throw;
        }

        await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
            "requested", null, null, ct);
        logger.LogInformation("Admin {ActorId} requested full refund for payment attempt {AttemptId}, order {OrderId}, amount {AmountMinor} {Currency}.",
            user.UserId, attempt.Id, attempt.OrderId, attempt.AmountMinor, attempt.Currency);

        if (string.IsNullOrWhiteSpace(attempt.ProviderTransactionReference))
        {
            // Không có capture reference: không gọi được refund provider. Không báo "đang hoàn tiền" giả —
            // giữ nguyên trạng thái tiền và đưa vào hàng chờ người xử lý.
            exception.RequiresManualReview = true;
            exception.ReconciliationNote = "missing_provider_capture_reference";
            await db.SaveChangesAsync(ct);
            await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
                "manual_review_missing_capture_reference", null, exception.ReconciliationNote, ct);
            return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
        }

        // Request key bền vững theo logical refund, KHÔNG dùng Idempotency-Key của caller (caller có thể
        // tái sử dụng key cho refund khác). Provider chỉ được gọi một lần cho một refund, ngoài transaction.
        PaymentProviderRefundResult refund;
        try
        {
            refund = await provider.CreateRefundAsync(new PaymentProviderRefundRequest(
                attempt.ProviderTransactionReference, attempt.AmountMinor, attempt.Currency,
                exception.ProviderRequestId!, reason), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or InvalidOperationException or JsonException)
        {
            // Outcome phía provider không xác định: không đánh Refunded. Worker sẽ gửi lại
            // cùng provider request ID sau khoảng chờ, nên PayPal trả về cùng logical refund.
            exception.RequiresManualReview = false;
            exception.ReconciliationNote = $"provider_refund_outcome_unknown:{ex.GetType().Name}";
            exception.NextReconciliationAt = DateTime.UtcNow + reconciliationOptions.ExpiryGrace;
            attempt.Status = PaymentStatus.UnknownPendingReconciliation;
            await db.SaveChangesAsync(ct);
            await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
                "provider_outcome_unknown_reconciliation_scheduled", null, exception.ReconciliationNote, ct);
            logger.LogWarning(ex, "Refund outcome is unknown for attempt {AttemptId}; reconciliation will retry request {ProviderRequestId}.",
                attempt.Id, exception.ProviderRequestId);
            return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: false);
        }

        exception.ProviderRefundReference = refund.ProviderRefundReference;
        await db.SaveChangesAsync(ct);

        if (refund.Status == PaymentProviderStatus.Succeeded)
        {
            if (refund.AmountMinor is not long refundedMinor || string.IsNullOrWhiteSpace(refund.Currency))
            {
                // Provider không báo được số tiền hoàn → chưa xác minh được money, không tự đánh Refunded.
                exception.RequiresManualReview = true;
                exception.ReconciliationNote = "provider_refund_money_unverified";
                await db.SaveChangesAsync(ct);
                await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
                    "manual_review_provider_money_unverified", refund.ProviderRefundReference, exception.ReconciliationNote, ct);
                return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
            }

            var applied = await settlement.ApplyVerifiedRefundAsync(
                exception.Id, refund.ProviderRefundReference, refundedMinor, refund.Currency, "admin_refund", ct);
            switch (applied.Outcome)
            {
                case PaymentSettlementOutcome.Settled:
                case PaymentSettlementOutcome.AlreadyResolved:
                    await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
                        "refunded", refund.ProviderRefundReference, applied.Outcome.ToString(), ct);
                    logger.LogInformation("Refund confirmed for attempt {AttemptId}, order {OrderId}, amount {AmountMinor} {Currency}, provider refund {ProviderRefundReference}.",
                        attempt.Id, attempt.OrderId, refundedMinor, refund.Currency, refund.ProviderRefundReference);
                    return RefundAccepted(id, PaymentStatus.Refunded, exception.Id, requiresManualReview: false);
                default:
                    exception.RequiresManualReview = true;
                    exception.ReconciliationNote = applied.Detail ?? applied.Outcome.ToString();
                    await db.SaveChangesAsync(ct);
                    await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
                        "manual_review_settlement_failed", refund.ProviderRefundReference, exception.ReconciliationNote, ct);
                    return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
            }
        }

        // Provider nhận refund nhưng chưa xác nhận xong: giữ exception Pending + reference để
        // reconciliation worker query lại (không gửi lại refund).
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        exception.RequiresManualReview = false;
        exception.NextReconciliationAt = DateTime.UtcNow + reconciliationOptions.ExpiryGrace;
        await db.SaveChangesAsync(ct);
        await WriteRefundAuditAsync(audit, http, user.UserId, attempt, reason,
            "provider_pending_reconciliation_scheduled", refund.ProviderRefundReference, refund.Status.ToString(), ct);
        return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: false);
    }

    private static async Task LockAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter("id", id));
        await command.ExecuteScalarAsync(ct);
    }

    private static Task WriteRefundAuditAsync(
        IAuditLogWriter audit, HttpContext http, Guid? actorId, PaymentAttempt attempt,
        string reason, string outcome, string? providerRefundReference, string? detail,
        CancellationToken ct) =>
        audit.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), actorId, "payment.refund", "payment_attempt", attempt.Id.ToString(),
            AuditMetadata.From(
                ("orderId", attempt.OrderId.ToString()),
                ("paymentAttemptId", attempt.Id.ToString()),
                ("amountMinor", attempt.AmountMinor.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("currency", attempt.Currency),
                ("reason", reason),
                ("outcome", outcome),
                ("providerRefundReference", providerRefundReference),
                ("detail", detail)),
            http.Connection.RemoteIpAddress?.ToString(),
            http.Request.Headers.UserAgent.ToString(),
            DateTimeOffset.UtcNow), ct);

    private static IResult RefundAccepted(Guid attemptId, PaymentStatus status, Guid exceptionId, bool requiresManualReview) =>
        Results.Accepted($"/api/admin/payments/{attemptId}/refunds", new
        {
            attemptId,
            status = status.ToString(),
            exceptionId,
            requiresManualReview
        });

    private sealed record CreateAttemptRequest(Guid? OrderId);
    private sealed record ManualReviewAcknowledgementRequest(bool Acknowledged);
    private sealed record RefundRequest(
        string? Reason, string? RefundReason, bool OverrideCheckedIn = false, string? OverrideReason = null);
}
