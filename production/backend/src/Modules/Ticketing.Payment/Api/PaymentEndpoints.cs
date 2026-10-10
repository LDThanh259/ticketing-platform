using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Persistence;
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

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/payments/attempts", CreateAttempt).RequireAuthorization();
        app.MapPost("/api/payments/paypal/attempts", CreatePayPalAttempt).RequireAuthorization();
        app.MapPost("/api/payments/paypal/capture", CapturePayPalPayment).RequireAuthorization();
        app.MapPost("/api/payments/webhooks/paypal", PayPalWebhook).WithName("PayPalWebhook");
        app.MapMethods("/api/payments/webhooks/vnpay/ipn", ["GET", "POST"], VnpayIpn);
        app.MapGet("/api/admin/payment-exceptions", ListExceptions)
            .RequireAuthorization("PrivilegedMfa");
        app.MapPost("/api/admin/payments/{id:guid}/refunds", Refund)
            .RequireAuthorization("PrivilegedMfa");
        return app;
    }

    private static async Task<IResult> ListExceptions(
        int page, int pageSize, string? type, string? status,
        PaymentDbContext db, ICurrentUserContext user, CancellationToken ct)
    {
        if (!user.IsAuthenticated || !user.HasRole("admin")) return Results.Forbid();
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize == 0 ? 20 : pageSize, 1, 100);

        var query = from exception in db.PaymentExceptions.AsNoTracking()
                    join attempt in db.PaymentAttempts.AsNoTracking()
                        on exception.PaymentAttemptId equals attempt.Id
                    select new { exception, attempt };
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(x => x.exception.Type == type);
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
                reconciliationAttempts = x.exception.ReconciliationAttempts,
                reconciliationNote = x.exception.ReconciliationNote,
                createdAt = x.exception.CreatedAt
            })
            .ToListAsync(ct);
        return Results.Ok(new { items, total, page, pageSize });
    }

    private static async Task<IResult> CreateAttempt(
        HttpContext http, PaymentDbContext db, BookingDbContext booking, VnpayAdapter vnpay,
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
            if (IsProviderMismatch(sameKey, "VNPay"))
                return IdempotencyKeyProviderConflict(sameKey.Provider);
            if (!vnpay.SupportsCurrency(sameKey.Currency))
                return CurrencyNotSupported("VNPay", sameKey.Currency);
            return Results.Ok(new
            {
                attemptId = sameKey.Id,
                redirectUrl = vnpay.CreateUrl(sameKey.ProviderReference, sameKey.AmountMinor, sameKey.Currency, orderId, sameKey.ExpiresAt)
            });
        }

        var order = await booking.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || order.ActorId != actor) return Results.NotFound();
        var now = await DatabaseNowAsync(db, ct);
        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= now)
            return Results.Conflict(new { error = "order_not_payable" });
        if (order.ExpiresAt - now < MinimumAttemptRemaining)
            return HoldExpiring();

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
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.AmountMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = now
        };
        db.Add(attempt);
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
            return Results.Conflict(new { error = "payment_attempt_active", provider = raced?.Provider });
        }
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
        HttpContext http, PaymentDbContext db, BookingDbContext booking, IPaymentProvider provider,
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
        var sameKey = await db.PaymentAttempts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
        if (sameKey is not null)
            return IsProviderMismatch(sameKey, "PayPal")
                ? IdempotencyKeyProviderConflict(sameKey.Provider)
                : sameKey.ReconciliationNote == "checkout_creation_failed_no_approval_url"
                    ? Results.Conflict(new { error = "checkout_creation_failed", retryWithNewIdempotencyKey = true })
                    : AttemptResponse(sameKey, now);
        var order = await booking.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || order.ActorId != actor) return Results.NotFound();
        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= now)
            return Results.Conflict(new { error = "order_not_payable" });
        if (order.ExpiresAt - now < MinimumAttemptRemaining)
            return HoldExpiring();

        // Provider phải hỗ trợ tiền tệ của order. Không có VND ở PayPal: sandbox trả
        // `422 CURRENCY_NOT_SUPPORTED`, tức lỗi CẤU HÌNH tất định — retry vô ích, và
        // để tới đó thì mỗi lần bấm lại đều đốt một idempotency key cùng một dòng
        // attempt rác. Chặn ở đây, TRƯỚC khi tạo attempt.
        if (!provider.SupportsCurrency(order.Currency))
            return CurrencyNotSupported(provider.ProviderName, order.Currency);

        // Order đã có attempt Pending (cùng provider để tiếp tục, hoặc provider khác thì
        // báo rõ) ⇒ không tạo attempt mới, không gọi PayPal tạo checkout mới.
        if (await PendingAttemptResponseAsync(db, actor, orderId, now, ct) is { } existing)
            return existing;

        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.AmountMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = now
        };
        attempt.Provider = "PayPal";
        db.PaymentAttempts.Add(attempt);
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
                    : AttemptResponse(concurrent, now);
            // INSERT thua cho một attempt Pending đã có sẵn (unique index trên OrderId khi
            // Status='Pending'). Quyết định lại bằng ĐÚNG quy tắc của nhánh thường — nếu
            // không, một attempt của provider khác sẽ bị trả như thể là PayPal.
            if (await PendingAttemptResponseAsync(db, actor, orderId, now, ct) is { } raced) return raced;
            return Results.Conflict(new { error = "payment_attempt_active" });
        }
        var webhookUrl = links.GetUriByName(http, "PayPalWebhook") ?? "/api/payments/webhooks/paypal";
        PaymentProviderCheckoutResult checkout;
        try
        {
            checkout = await provider.CreateCheckoutAsync(new PaymentProviderCreateRequest(
                attempt.Id, orderId, attempt.ProviderReference, attempt.AmountMinor, attempt.Currency,
                "", webhookUrl), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or InvalidOperationException or JsonException)
        {
            // Không log ProviderApprovalUrl/RedirectUrl: đó là secret của buyer. `ex.Message`
            // của PayPalAdapter chỉ chứa mã HTTP ("PayPal returned 422.") hoặc tên property
            // thiếu — không có credential, không có body của provider.
            logger.LogWarning(
                ex,
                "PayPal checkout creation failed for attempt {AttemptId} order {OrderId} buyer {ActorId} " +
                "amount {AmountMinor} {Currency}: {Reason}",
                attempt.Id, orderId, actor, order.AmountMinor, order.Currency, ex.Message);
            // Creation may have reached PayPal, but no approval URL was returned to the buyer.
            // Retain the local request/reference for audit; release the Pending/order constraint.
            // Cleanup must survive cancellation of the original HTTP request.
            using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await db.Entry(attempt).ReloadAsync(cleanupTimeout.Token);
                if (attempt.Status == PaymentStatus.Pending)
                {
                    attempt.Status = PaymentStatus.Expired;
                    attempt.NextReconciliationAt = null;
                    attempt.ReconciliationNote = "checkout_creation_failed_no_approval_url";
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
        if (attempt.Status != PaymentStatus.Pending)
            return Results.Conflict(new { error = "payment_attempt_active" });
        attempt.ProviderReference = checkout.ProviderReference;
        // Lưu approval URL cùng lúc với reference: đây là lần DUY NHẤT provider trả nó, và
        // buyer cần dùng lại đúng URL này khi retry/quay lại checkout.
        attempt.ProviderApprovalUrl = checkout.RedirectUrl;
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/payments/paypal/attempts/{attempt.Id}", new
        {
            attemptId = attempt.Id, provider = provider.ProviderName,
            providerReference = attempt.ProviderReference, status = attempt.Status.ToString(),
            redirectUrl = checkout.RedirectUrl
        });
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
    private static async Task<IResult?> PendingAttemptResponseAsync(
        PaymentDbContext db, Guid actor, Guid orderId, DateTime now, CancellationToken ct)
    {
        var pending = await db.PaymentAttempts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct);
        if (pending is null) return null;

        return pending.ActorId == actor
            && string.Equals(pending.Provider, "PayPal", StringComparison.OrdinalIgnoreCase)
            && pending.ExpiresAt > now
            ? AttemptResponse(pending, now)
            : Results.Conflict(new { error = "payment_attempt_active", provider = pending.Provider });
    }

    /// <summary>
    /// Contract chung cho mọi nhánh "trả lại attempt PayPal đã có" (replay cùng key, key mới
    /// khi còn attempt Pending, và race khi INSERT thua):
    ///   - Attempt còn dùng được + đã lưu approval URL → 200 kèm `redirectUrl` để buyer tiếp tục
    ///     đúng PayPal approval đó. KHÔNG gọi provider, không tạo checkout/attempt mới.
    ///   - Attempt còn dùng được nhưng KHÔNG có URL (attempt tạo trước khi cột này tồn tại, hoặc
    ///     tiến trình chết giữa chừng) → 409 `approval_url_unavailable`. Tuyệt đối không bịa URL.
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
        IPaymentSettlementService settlement, CancellationToken ct)
    {
        using var reader = new StreamReader(http.Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);
        var headers = http.Request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        PaymentProviderWebhookResult? webhook;
        try
        {
            webhook = await provider.VerifyWebhookAsync(new PaymentProviderWebhookRequest(headers, rawBody), ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            // JsonException xảy ra khi PayPal gửi body không phải JSON (đường bị đẩy sai,
            // proxy cắt body, scanner quét nhầm endpoint). Lỗi của phía gửi không được
            // thành 500 — PayPal coi 5xx là lỗi hạ tầng và sẽ retry vô ích.
            return Results.BadRequest(new { error = "invalid_paypal_webhook" });
        }

        if (webhook is null) return Results.BadRequest(new { error = "invalid_paypal_signature" });

        var attempt = await db.PaymentAttempts.AsNoTracking().SingleOrDefaultAsync(
            x => x.Provider == "PayPal" && x.ProviderReference == webhook.ProviderReference, ct);
        if (attempt is null || webhook.Status != PaymentProviderStatus.Succeeded)
            return Results.Ok(new { status = "ignored" });

        // Dedup + transition + outbox nằm trong một transaction của settlement service: webhook lặp
        // không double update và không double outbox.
        var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
            attempt.Id,
            webhook.ProviderReference,
            $"paypal:{webhook.ProviderEventKey}",
            webhook.TransactionReference,
            webhook.AmountMinor,
            webhook.Currency,
            Source: "paypal_webhook"), ct);

        return result.Outcome switch
        {
            PaymentSettlementOutcome.Settled => Results.Ok(new { status = "processed" }),
            PaymentSettlementOutcome.LateSuccessRefundPending => Results.Ok(new { status = "late_success_refund_pending" }),
            PaymentSettlementOutcome.Duplicate => Results.Ok(new { status = "duplicate" }),
            PaymentSettlementOutcome.AlreadyResolved => Results.Ok(new { status = "acknowledged" }),
            PaymentSettlementOutcome.AmountMismatch => Results.BadRequest(new { error = "paypal_amount_mismatch" }),
            PaymentSettlementOutcome.ReferenceMismatch => Results.BadRequest(new { error = "paypal_reference_mismatch" }),
            // Inventory không còn thuộc hold: trả lỗi để PayPal gửi lại webhook, trạng thái tiền giữ nguyên.
            PaymentSettlementOutcome.InventoryUnavailable => Results.StatusCode(StatusCodes.Status500InternalServerError),
            _ => Results.Ok(new { status = "ignored" })
        };
    }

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
        IPaymentProvider provider, IPaymentSettlementService settlement,
        IOrderAcceptedTicketLookup acceptedTickets, IAuditLogWriter audit, CancellationToken ct)
    {
        if (!user.IsAuthenticated || !user.HasRole("admin")) return Results.Forbid();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<RefundRequest>(http.Request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        if (string.IsNullOrWhiteSpace(request?.Reason))
            return Results.BadRequest(new { error = "refund_reason_required" });
        var reason = request.Reason.Trim();
        var overrideReason = request.OverrideReason?.Trim();
        if (request.OverrideCheckedIn && string.IsNullOrWhiteSpace(overrideReason))
            return Results.BadRequest(new { error = "refund_override_reason_required" });
        if (overrideReason?.Length > 1000)
            return Results.BadRequest(new { error = "refund_override_reason_too_long" });

        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (attempt is null) return Results.NotFound();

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

        // Unique (PaymentAttemptId, Type) chọn đúng MỘT logical refund cho mỗi payment:
        // caller dùng key khác cũng không tạo refund thứ hai và không gọi provider lần hai.
        var exception = new PaymentException
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = PaymentExceptionTypes.RefundPendingProviderConfirmation,
            IdempotencyKey = key, Reason = reason, AmountMinor = attempt.AmountMinor,
            ProviderReference = attempt.ProviderReference, Status = PaymentExceptionStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };
        db.PaymentExceptions.Add(exception);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.PaymentExceptions.AsNoTracking().SingleAsync(
                x => x.PaymentAttemptId == id && x.Type == PaymentExceptionTypes.RefundPendingProviderConfirmation, ct);
            var current = await db.PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == id, ct);
            return RefundAccepted(id, current.Status, winner.Id, winner.RequiresManualReview);
        }

        if (string.IsNullOrWhiteSpace(attempt.ProviderTransactionReference))
        {
            // Không có capture reference: không gọi được refund provider. Không báo "đang hoàn tiền" giả —
            // giữ nguyên trạng thái tiền và đưa vào hàng chờ người xử lý.
            exception.RequiresManualReview = true;
            exception.ReconciliationNote = "missing_provider_capture_reference";
            await db.SaveChangesAsync(ct);
            return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
        }

        // Request key bền vững theo logical refund, KHÔNG dùng Idempotency-Key của caller (caller có thể
        // tái sử dụng key cho refund khác). Provider chỉ được gọi một lần cho một refund, ngoài transaction.
        var providerRequestKey = $"refund-{exception.Id:N}";
        PaymentProviderRefundResult refund;
        try
        {
            refund = await provider.CreateRefundAsync(new PaymentProviderRefundRequest(
                attempt.ProviderTransactionReference, attempt.AmountMinor, attempt.Currency,
                providerRequestKey, reason), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException
            or InvalidOperationException or JsonException)
        {
            // Outcome phía provider KHÔNG xác định: tuyệt đối không gửi lại refund và không tự đánh Refunded.
            exception.RequiresManualReview = true;
            exception.ReconciliationNote = $"provider_refund_unknown:{ex.GetType().Name}";
            await db.SaveChangesAsync(ct);
            return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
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
                return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
            }

            var applied = await settlement.ApplyVerifiedRefundAsync(
                exception.Id, refund.ProviderRefundReference, refundedMinor, refund.Currency, "admin_refund", ct);
            switch (applied.Outcome)
            {
                case PaymentSettlementOutcome.Settled:
                case PaymentSettlementOutcome.AlreadyResolved:
                    return RefundAccepted(id, PaymentStatus.Refunded, exception.Id, requiresManualReview: false);
                default:
                    exception.RequiresManualReview = true;
                    exception.ReconciliationNote = applied.Detail ?? applied.Outcome.ToString();
                    await db.SaveChangesAsync(ct);
                    return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: true);
            }
        }

        // Provider nhận refund nhưng chưa xác nhận xong: giữ exception Pending + reference để
        // reconciliation worker query lại (không gửi lại refund).
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        await db.SaveChangesAsync(ct);
        return RefundAccepted(id, attempt.Status, exception.Id, requiresManualReview: false);
    }

    private static IResult RefundAccepted(Guid attemptId, PaymentStatus status, Guid exceptionId, bool requiresManualReview) =>
        Results.Accepted($"/api/admin/payments/{attemptId}/refunds", new
        {
            attemptId,
            status = status.ToString(),
            exceptionId,
            requiresManualReview
        });

    private sealed record CreateAttemptRequest(Guid? OrderId);
    private sealed record RefundRequest(
        string? Reason, bool OverrideCheckedIn = false, string? OverrideReason = null);
}
