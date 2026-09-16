using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Ticketing.Payment.Contracts;

namespace Ticketing.Payment.Api;

public static class PaymentEndpoints
{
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
                currency = x.attempt.Currency,
                providerReference = x.exception.ProviderReference,
                idempotencyKey = x.exception.IdempotencyKey,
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

        var replay = await db.PaymentAttempts.FirstOrDefaultAsync(
            x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
        if (replay is not null)
            return Results.Ok(new
            {
                attemptId = replay.Id,
                redirectUrl = vnpay.CreateUrl(replay.ProviderReference, replay.AmountMinor, replay.Currency, orderId)
            });

        var order = await booking.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || order.ActorId != actor) return Results.NotFound();
        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= DateTime.UtcNow)
            return Results.Conflict(new { error = "order_not_payable" });
        if (await db.PaymentAttempts.AnyAsync(
                x => x.OrderId == orderId && x.Status == PaymentStatus.Pending
                    && x.ExpiresAt > DateTime.UtcNow, ct))
            return Results.Conflict(new { error = "payment_attempt_active" });

        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.AmountMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = DateTime.UtcNow
        };
        db.Add(attempt);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            replay = await db.PaymentAttempts.FirstOrDefaultAsync(
                x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
            if (replay is not null)
                return Results.Ok(new
                {
                    attemptId = replay.Id,
                    redirectUrl = vnpay.CreateUrl(replay.ProviderReference, replay.AmountMinor, replay.Currency, orderId)
                });
            return Results.Conflict(new { error = "payment_attempt_active" });
        }
        return Results.Created($"/api/payments/attempts/{attempt.Id}", new
        {
            attemptId = attempt.Id,
            redirectUrl = vnpay.CreateUrl(attempt.ProviderReference, attempt.AmountMinor, attempt.Currency, orderId)
        });
    }

    private static async Task<IResult> CreatePayPalAttempt(
        HttpContext http, PaymentDbContext db, BookingDbContext booking, IPaymentProvider provider,
        ICurrentUserContext user, LinkGenerator links, CancellationToken ct)
    {
        if (!string.Equals(provider.ProviderName, "PayPal", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (user.UserId is not Guid actor) return Results.Unauthorized();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<CreateAttemptRequest>(http.Request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), ct);
        if (request?.OrderId is not Guid orderId) return Results.BadRequest(new { error = "order_id_required" });
        var replay = await db.PaymentAttempts.FirstOrDefaultAsync(
            x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
        if (replay is not null)
            return Results.Ok(new { attemptId = replay.Id, providerReference = replay.ProviderReference, status = replay.Status.ToString() });
        var order = await booking.Orders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        if (order is null || order.ActorId != actor) return Results.NotFound();
        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= DateTime.UtcNow)
            return Results.Conflict(new { error = "order_not_payable" });
        if (await db.PaymentAttempts.AnyAsync(x => x.OrderId == orderId && x.Status == PaymentStatus.Pending, ct))
            return Results.Conflict(new { error = "payment_attempt_active" });

        var attempt = new PaymentAttempt
        {
            Id = Guid.NewGuid(), OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            ProviderReference = $"TP{Guid.NewGuid():N}", AmountMinor = order.AmountMinor,
            Currency = order.Currency, Status = PaymentStatus.Pending, ExpiresAt = order.ExpiresAt,
            CreatedAt = DateTime.UtcNow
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
            var concurrent = await db.PaymentAttempts.FirstOrDefaultAsync(
                x => x.ActorId == actor && x.OrderId == orderId && x.IdempotencyKey == key, ct);
            return concurrent is null
                ? Results.Conflict(new { error = "payment_attempt_active" })
                : Results.Ok(new { attemptId = concurrent.Id, providerReference = concurrent.ProviderReference, status = concurrent.Status.ToString() });
        }
        var webhookUrl = links.GetUriByName(http, "PayPalWebhook") ?? "/api/payments/webhooks/paypal";
        var checkout = await provider.CreateCheckoutAsync(new PaymentProviderCreateRequest(
            attempt.Id, orderId, attempt.ProviderReference, attempt.AmountMinor, attempt.Currency,
            "", webhookUrl), ct);
        attempt.ProviderReference = checkout.ProviderReference;
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/payments/paypal/attempts/{attempt.Id}", new
        {
            attemptId = attempt.Id, provider = provider.ProviderName,
            providerReference = attempt.ProviderReference, redirectUrl = checkout.RedirectUrl
        });
    }

    private static async Task<IResult> PayPalWebhook(
        HttpContext http, PaymentDbContext db, BookingDbContext booking,
        InventoryDbContext inventoryDb, IInventoryReservationService inventory,
        IPaymentProvider provider, IOutboxRepository outbox, ICrossModuleUnitOfWork uow,
        CancellationToken ct)
    {
        using var reader = new StreamReader(http.Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);
        var headers = http.Request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        PaymentProviderWebhookResult? webhook;
        try { webhook = await provider.VerifyWebhookAsync(new PaymentProviderWebhookRequest(headers, rawBody), ct); }
        catch (InvalidOperationException) { return Results.BadRequest(new { error = "invalid_paypal_webhook" }); }
        if (webhook is null) return Results.BadRequest(new { error = "invalid_paypal_signature" });
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(
            x => x.Provider == "PayPal" && x.ProviderReference == webhook.ProviderReference, ct);
        if (attempt is null || webhook.Status != PaymentProviderStatus.Succeeded)
            return Results.Ok(new { status = "ignored" });
        if (webhook.AmountMinor != attempt.AmountMinor || !string.Equals(webhook.Currency, attempt.Currency, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "paypal_amount_mismatch" });

        await uow.BeginAsync(ct); uow.Enlist(db); uow.Enlist(booking); uow.Enlist(inventoryDb);
        var providerEvent = new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = $"paypal:{webhook.ProviderEventKey}",
            ProviderReference = attempt.ProviderReference, CreatedAt = DateTime.UtcNow
        };
        db.ProviderEvents.Add(providerEvent);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { await uow.RollbackAsync(ct); return Results.Ok(new { status = "duplicate" }); }
        if (attempt.Status != PaymentStatus.Pending)
        {
            providerEvent.ResponseJson = "{\"status\":\"acknowledged\"}";
            await db.SaveChangesAsync(ct); await uow.CommitAsync(ct);
            return Results.Ok(new { status = "acknowledged" });
        }
        var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId, ct);
        attempt.ProviderTransactionReference = webhook.TransactionReference;
        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= DateTime.UtcNow)
        {
            db.PaymentExceptions.Add(new PaymentException
            {
                Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = "LateSuccessRefundPending",
                AmountMinor = attempt.AmountMinor, ProviderReference = attempt.ProviderReference,
                Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
            });
            attempt.Status = PaymentStatus.UnknownPendingReconciliation;
            order.Status = OrderStatus.LateSuccessRefundPending;
            await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.late_success_refund_pending",
                new { attemptId = attempt.Id, amountMinor = attempt.AmountMinor, reference = attempt.ProviderReference },
                uow.Connection!, uow.Transaction, ct);
        }
        else
        {
            var hold = await booking.Holds.Include(x => x.Items).SingleAsync(x => x.Id == order.HoldId, ct);
            var seatIds = hold.Items.Where(x => x.InventoryUnitId.HasValue).Select(x => x.InventoryUnitId!.Value).ToArray();
            var buckets = hold.Items.Where(x => x.BucketId.HasValue).GroupBy(x => x.BucketId!.Value)
                .ToDictionary(x => x.Key, x => x.Sum(i => i.Quantity));
            await inventory.MarkSoldAsync(hold.Id, DateTime.UtcNow, seatIds, buckets, ct);
            hold.Status = HoldStatus.Converted; order.Status = OrderStatus.Paid; order.PaidAt = DateTime.UtcNow;
            attempt.Status = PaymentStatus.Paid; attempt.PaidAt = order.PaidAt;
            await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
                new { attemptId = attempt.Id, orderId = order.Id }, uow.Connection!, uow.Transaction, ct);
        }
        await booking.SaveChangesAsync(ct);
        providerEvent.ResponseJson = "{\"status\":\"processed\"}";
        await db.SaveChangesAsync(ct); await uow.CommitAsync(ct);
        return Results.Ok(new { status = "processed" });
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

        var capture = await provider.CapturePaymentAsync(attempt.ProviderReference, ct);
        return Results.Ok(new
        {
            status = capture.Status.ToString(),
            transactionReference = capture.TransactionReference
        });
    }

    private sealed record CapturePayPalRequest(string OrderToken);

    private static async Task<IResult> VnpayIpn(
        HttpContext http, PaymentDbContext db, BookingDbContext booking,
        InventoryDbContext inventoryDb, IInventoryReservationService inventory, VnpayAdapter vnpay,
        IOutboxRepository outbox, ICrossModuleUnitOfWork uow,
        CancellationToken ct)
    {
        var values = http.Request.Query.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.Ordinal);
        if (!vnpay.Verify(values)) return Results.Json(new { RspCode = "97", Message = "Invalid signature" });
        if (!values.TryGetValue("vnp_TxnRef", out var reference)
            || !values.TryGetValue("vnp_Amount", out var rawAmount))
            return Results.Json(new { RspCode = "01", Message = "Missing data" });
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(
            x => x.ProviderReference == reference, ct);
        if (attempt is null || values.GetValueOrDefault("vnp_TmnCode") != vnpay.MerchantCode)
            return Results.Json(new { RspCode = "01", Message = "Order not found" });
        if (!long.TryParse(rawAmount, out var providerAmount)
            || providerAmount != checked(attempt.AmountMinor * 100)
            || values.GetValueOrDefault("vnp_CurrCode") != attempt.Currency)
            return Results.Json(new { RspCode = "04", Message = "Invalid amount" });

        var eventKey = $"{reference}:{values.GetValueOrDefault("vnp_TransactionNo")}:{values.GetValueOrDefault("vnp_ResponseCode")}";
        var existing = await db.ProviderEvents.SingleOrDefaultAsync(
            x => x.ProviderEventKey == eventKey, ct);
        if (existing is not null) return Results.Content(existing.ResponseJson, "application/json");

        await uow.BeginAsync(ct);
        uow.Enlist(db);
        uow.Enlist(booking);
        uow.Enlist(inventoryDb);

        // Reserve the provider event inside the same transaction before changing state.
        // A concurrent duplicate blocks on the unique index and cannot mutate business state.
        var providerEvent = new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = eventKey, ProviderReference = reference,
            CreatedAt = DateTime.UtcNow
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
            var duplicate = await db.ProviderEvents.SingleAsync(
                x => x.ProviderEventKey == eventKey, ct);
            return Results.Content(duplicate.ResponseJson, "application/json");
        }

        var response = new { RspCode = "00", Message = "Confirm Success" };
        // A provider success is actionable only while the attempt is pending.
        // Any later retry must ACK without changing an already-resolved state.
        if (attempt.Status != PaymentStatus.Pending)
        {
            providerEvent.ResponseJson = JsonSerializer.Serialize(response);
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
            return Results.Content(providerEvent.ResponseJson, "application/json");
        }

        var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId, ct);
        if (values.GetValueOrDefault("vnp_ResponseCode") != "00")
        {
            var failedJson = JsonSerializer.Serialize(new { RspCode = "00", Message = "Confirm Success" });
            providerEvent.ResponseJson = failedJson;
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
            return Results.Content(failedJson, "application/json");
        }

        if (order.Status != OrderStatus.PendingPayment || order.ExpiresAt <= DateTime.UtcNow)
        {
            db.PaymentExceptions.Add(new PaymentException
            {
                Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = "LateSuccessRefundPending",
                AmountMinor = attempt.AmountMinor, ProviderReference = reference,
                Status = PaymentExceptionStatus.Pending, CreatedAt = DateTime.UtcNow
            });
            attempt.Status = PaymentStatus.UnknownPendingReconciliation;
            order.Status = OrderStatus.LateSuccessRefundPending;
            providerEvent.ResponseJson = JsonSerializer.Serialize(response);
            await outbox.WriteAsync("payment", attempt.Id.ToString(),
                "payment.late_success_refund_pending",
                new { attemptId = attempt.Id, amountMinor = attempt.AmountMinor, reference },
                uow.Connection!, uow.Transaction, ct);
            await booking.SaveChangesAsync(ct);
        }
        else
        {
            var hold = await booking.Holds.Include(x => x.Items)
                .SingleAsync(x => x.Id == order.HoldId, ct);
            var seatIds = hold.Items.Where(x => x.InventoryUnitId.HasValue)
                .Select(x => x.InventoryUnitId!.Value).ToArray();
            var buckets = hold.Items.Where(x => x.BucketId.HasValue)
                .GroupBy(x => x.BucketId!.Value)
                .ToDictionary(x => x.Key, x => x.Sum(i => i.Quantity));
            await inventory.MarkSoldAsync(hold.Id, DateTime.UtcNow, seatIds, buckets, ct);
            hold.Status = HoldStatus.Converted;
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow;
            attempt.Status = PaymentStatus.Paid;
            attempt.PaidAt = order.PaidAt;
            await booking.SaveChangesAsync(ct);
            providerEvent.ResponseJson = JsonSerializer.Serialize(response);
            await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
                new { attemptId = attempt.Id, orderId = order.Id }, uow.Connection!, uow.Transaction, ct);
        }

        await db.SaveChangesAsync(ct);
        if (providerEvent.ResponseJson.Length == 0)
            providerEvent.ResponseJson = JsonSerializer.Serialize(response);
        await uow.CommitAsync(ct);
        var json = providerEvent.ResponseJson;
        return Results.Content(json, "application/json");
    }

    private static async Task<IResult> Refund(
        HttpContext http, Guid id, PaymentDbContext db, ICurrentUserContext user,
        IPaymentProvider provider, IOutboxRepository outbox, ICrossModuleUnitOfWork uow,
        CancellationToken ct)
    {
        if (!user.IsAuthenticated || !user.HasRole("admin")) return Results.Forbid();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<RefundRequest>(http.Request.Body, cancellationToken: ct);
        if (string.IsNullOrWhiteSpace(request?.Reason))
            return Results.BadRequest(new { error = "refund_reason_required" });
        var reason = request.Reason.Trim();
        var attempt = await db.PaymentAttempts.FindAsync([id], ct);
        if (attempt is null) return Results.NotFound();
        var replay = await db.PaymentExceptions.SingleOrDefaultAsync(
            x => x.PaymentAttemptId == id && x.Type == "RefundPendingProviderConfirmation"
                && x.IdempotencyKey == key, ct);
        if (replay is not null)
            return Results.Accepted($"/api/admin/payments/{id}/refunds",
                new { attemptId = id, status = attempt.Status.ToString(), exceptionId = replay.Id });
        if (attempt.Status is not (PaymentStatus.Paid or PaymentStatus.UnknownPendingReconciliation))
            return Results.Conflict(new { error = "payment_not_refundable" });
        var existing = await db.PaymentExceptions.SingleOrDefaultAsync(
            x => x.PaymentAttemptId == id && x.Type == "RefundPendingProviderConfirmation", ct);
        if (existing is not null)
            return Results.Accepted($"/api/admin/payments/{id}/refunds",
                new { attemptId = id, status = attempt.Status.ToString(), exceptionId = existing.Id });
        var exception = new PaymentException
        {
            Id = Guid.NewGuid(), PaymentAttemptId = attempt.Id, Type = "RefundPendingProviderConfirmation",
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
            attempt = await db.PaymentAttempts.FindAsync([id], ct)
                ?? throw new InvalidOperationException("Payment disappeared during refund idempotency check.");
            var duplicate = await db.PaymentExceptions.SingleAsync(
                x => x.PaymentAttemptId == id && x.Type == "RefundPendingProviderConfirmation", ct);
            return Results.Accepted($"/api/admin/payments/{id}/refunds",
                new { attemptId = id, status = attempt.Status.ToString(), exceptionId = duplicate.Id });
        }

        if (attempt.Provider == "PayPal" && !string.IsNullOrWhiteSpace(attempt.ProviderTransactionReference))
        {
            try
            {
                var refund = await provider.CreateRefundAsync(new PaymentProviderRefundRequest(
                    attempt.ProviderTransactionReference, attempt.AmountMinor, attempt.Currency, key, reason), ct);
                exception.ProviderRefundReference = refund.ProviderRefundReference;
                await db.SaveChangesAsync(ct);
                if (refund.Status == PaymentProviderStatus.Succeeded)
                {
                    await uow.BeginAsync(ct);
                    uow.Enlist(db);
                    exception.Status = PaymentExceptionStatus.Refunded;
                    attempt.Status = PaymentStatus.Refunded;
                    attempt.RefundedAt = DateTime.UtcNow;
                    await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.refunded",
                        new { attemptId = attempt.Id, providerRefundReference = refund.ProviderRefundReference },
                        uow.Connection!, uow.Transaction, ct);
                    await db.SaveChangesAsync(ct);
                    await uow.CommitAsync(ct);
                    return Results.Accepted($"/api/admin/payments/{id}/refunds",
                        new { attemptId = id, status = attempt.Status.ToString(), exceptionId = exception.Id });
                }
            }
            catch (HttpRequestException)
            {
                // Keep the durable Pending record for reconciliation.
            }
        }
        attempt.Status = PaymentStatus.UnknownPendingReconciliation;
        await db.SaveChangesAsync(ct);
        return Results.Accepted($"/api/admin/payments/{id}/refunds",
            new { attemptId = id, status = attempt.Status.ToString(), exceptionId = exception.Id });
    }

    private sealed record CreateAttemptRequest(Guid? OrderId);
    private sealed record RefundRequest(string? Reason);
}
