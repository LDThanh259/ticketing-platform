using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Api;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/payments/attempts", CreateAttempt).RequireAuthorization();
        app.MapMethods("/api/payments/webhooks/vnpay/ipn", ["GET", "POST"], VnpayIpn);
        app.MapPost("/api/admin/payments/{id:guid}/refunds", Refund)
            .RequireAuthorization("PrivilegedMfa");
        return app;
    }

    private static async Task<IResult> CreateAttempt(
        HttpContext http, PaymentDbContext db, BookingDbContext booking, VnpayAdapter vnpay,
        ICurrentUserContext user, CancellationToken ct)
    {
        if (user.UserId is not Guid actor) return Results.Unauthorized();
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length is < 1 or > 255) return Results.BadRequest(new { error = "invalid_idempotency_key" });
        var request = await JsonSerializer.DeserializeAsync<CreateAttemptRequest>(
            http.Request.Body, cancellationToken: ct);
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
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/payments/attempts/{attempt.Id}", new
        {
            attemptId = attempt.Id,
            redirectUrl = vnpay.CreateUrl(attempt.ProviderReference, attempt.AmountMinor, attempt.Currency, orderId)
        });
    }

    private static async Task<IResult> VnpayIpn(
        HttpContext http, PaymentDbContext db, BookingDbContext booking,
        IInventoryReservationService inventory, VnpayAdapter vnpay, IOutboxRepository outbox,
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

        var response = new { RspCode = "00", Message = "Confirm Success" };
        var order = await booking.Orders.SingleAsync(x => x.Id == attempt.OrderId, ct);
        if (values.GetValueOrDefault("vnp_ResponseCode") != "00")
        {
            var failedJson = JsonSerializer.Serialize(new { RspCode = "00", Message = "Confirm Success" });
            db.ProviderEvents.Add(new PaymentProviderEvent
            {
                Id = Guid.NewGuid(), ProviderEventKey = eventKey, ProviderReference = reference,
                ResponseJson = failedJson, CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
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
            attempt.Status = PaymentStatus.Paid;
            await db.SaveChangesAsync(ct);
            await outbox.WriteAsync("payment", attempt.Id.ToString(),
                "payment.late_success_refund_pending",
                new { attemptId = attempt.Id, amountMinor = attempt.AmountMinor, reference }, ct);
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
            await db.SaveChangesAsync(ct);
            await outbox.WriteAsync("payment", attempt.Id.ToString(), "payment.confirmed",
                new { attemptId = attempt.Id, orderId = order.Id }, ct);
        }

        var json = JsonSerializer.Serialize(response);
        db.ProviderEvents.Add(new PaymentProviderEvent
        {
            Id = Guid.NewGuid(), ProviderEventKey = eventKey, ProviderReference = reference,
            ResponseJson = json, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return Results.Content(json, "application/json");
    }

    private static async Task<IResult> Refund(
        Guid id, PaymentDbContext db, ICurrentUserContext user, CancellationToken ct)
    {
        if (!user.IsAuthenticated || !user.HasRole("admin")) return Results.Forbid();
        var attempt = await db.PaymentAttempts.FindAsync([id], ct);
        if (attempt is null) return Results.NotFound();
        if (attempt.Status != PaymentStatus.Paid)
            return Results.Conflict(new { error = "payment_not_refundable" });
        attempt.Status = PaymentStatus.Refunded;
        attempt.RefundedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { attemptId = id, status = attempt.Status.ToString() });
    }

    private sealed record CreateAttemptRequest(Guid? OrderId);
}
