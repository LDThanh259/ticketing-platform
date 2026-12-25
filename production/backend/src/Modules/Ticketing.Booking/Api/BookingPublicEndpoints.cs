using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Commands;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Booking.Api;

/// <summary>
/// Public Booking API — contract đã chốt cho buyer journey (BOOKING-003..007).
///
///   POST   /api/booking/holds        201 tạo mới / 200 idempotent replay
///   GET    /api/booking/holds/{id}   200 (chỉ owner; hold lạ và không tồn tại cùng 404)
///   DELETE /api/booking/holds/{id}   200 idempotent, release inventory đúng một lần
///   POST   /api/booking/orders       201 tạo mới / 200 idempotent replay
///   GET    /api/booking/orders       200 { items, totalCount, page, pageSize }
///   GET    /api/booking/orders/{id}  200 (chỉ owner; đơn lạ và không tồn tại cùng 404)
///   GET    /api/booking/orders/{id}/receipt  200 (chỉ owner, đơn Paid; contact fields, no-store)
///   GET    /api/booking/orders/{id}/transfer-instructions  200 (chỉ owner, đơn còn chờ thanh toán; 409 khi hết hạn/đã xong; no-store)
///   GET    /api/booking/pending-checkouts   200 { items, serverTime } — hold/đơn chưa xong của actor
///
/// Auth: RequireAuthorization() trên cả group + resolve actor từ ICurrentUserContext.
/// Body KHÔNG bao giờ mang actor/user id — client gửi thêm cũng bị bỏ qua.
/// Không route nào gọi payment gateway: khởi tạo thanh toán là việc của Payments module.
/// </summary>
public static class BookingPublicEndpoints
{
    private const int IdempotencyKeyMinLength = 1;
    private const int IdempotencyKeyMaxLength = 255;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapBookingPublicEndpoints(this IEndpointRouteBuilder app)
    {
        // Guest checkout remains off for the MVP until the owner decides its default and verification policy.
        var group = app.MapGroup("/api/booking").RequireAuthorization().WithTags("Booking");

        // Mỗi policy gộp ngân sách theo actor VÀ theo IP: request phải vượt cả hai.
        // Write = thay đổi trạng thái tồn kho, ngưỡng thấp; Read = rẻ hơn, ngưỡng cao.
        group.MapPost("/holds", CreateHoldAsync).RequireRateLimiting(BookingRateLimitPolicies.Write);
        group.MapGet("/holds/{id:guid}", GetHoldAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/holds/{id:guid}/quote", GetQuoteAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapDelete("/holds/{id:guid}", CancelHoldAsync).RequireRateLimiting(BookingRateLimitPolicies.Write);
        group.MapPost("/orders", CreateOrderAsync).RequireRateLimiting(BookingRateLimitPolicies.Write);
        group.MapPost("/orders/{id:guid}/cancel", CancelOrderAsync).RequireRateLimiting(BookingRateLimitPolicies.Write);
        group.MapGet("/orders", ListOrdersAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/orders/{id:guid}", GetOrderAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/orders/{id:guid}/checkout", GetOrderCheckoutAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/orders/{id:guid}/receipt", GetOrderReceiptAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/orders/{id:guid}/transfer-instructions", GetTransferInstructionsAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);
        group.MapGet("/pending-checkouts", ListPendingCheckoutsAsync).RequireRateLimiting(BookingRateLimitPolicies.Read);

        return app;
    }

    // ------------------------------------------------------------------
    // Holds
    // ------------------------------------------------------------------

    private static async Task<IResult> CreateHoldAsync(
        HttpContext http,
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Trim().Length < IdempotencyKeyMinLength || key.Length > IdempotencyKeyMaxLength)
        {
            return BookingProblem.Validation(http, "Idempotency-Key header must be 1..255 characters.");
        }

        CreateHoldBody? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<CreateHoldBody>(http.Request.Body, JsonOptions, ct);
        }
        catch (JsonException)
        {
            return BookingProblem.Validation(http, "Request body is not valid JSON.");
        }

        if (body is null || body.ShowId == Guid.Empty)
        {
            return BookingProblem.Validation(http, "showId is required.");
        }

        var seats = body.Seats ?? [];
        var gaItems = body.GaItems ?? [];
        if (seats.Count == 0 && gaItems.Count == 0)
        {
            return BookingProblem.Validation(http, "At least one seat or GA item is required.");
        }

        if (gaItems.Any(g => g.Quantity <= 0))
        {
            return BookingProblem.Validation(http, "gaItems[].quantity must be greater than zero.");
        }

        if (seats.Any(s => s.InventoryUnitId == Guid.Empty) || gaItems.Any(g => g.BucketId == Guid.Empty))
        {
            return BookingProblem.Validation(http, "seats[].inventoryUnitId and gaItems[].bucketId must be non-empty UUIDs.");
        }

        var request = new CreateHoldRequest(
            body.ShowId,
            seats.Select(s => new SeatHoldRequest(s.InventoryUnitId)).ToList(),
            gaItems.Select(g => new GaHoldRequest(g.BucketId, g.Quantity)).ToList(),
            key);

        var logger = loggerFactory.CreateLogger("BookingPublicEndpoints");
        var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<CreateHoldHandler, CreateHoldResult>(
            scopeFactory, handler => handler.HandleAsync(request, actor, ct),
            "booking.create_hold", logger, ct);

        if (!result.Success)
        {
            var extensions = new Dictionary<string, object?>();
            if (result.ExistingHoldId is { } existingHoldId)
                extensions["existingHoldId"] = existingHoldId;
            if (result.ExistingOrderId is { } existingOrderId)
                extensions["existingOrderId"] = existingOrderId;
            if (result.ExistingOrderHoldId is { } existingOrderHoldId)
                extensions["existingOrderHoldId"] = existingOrderHoldId;
            return BookingProblem.Result(
                http,
                result.ErrorCode ?? BookingErrorCode.Validation,
                result.ErrorMessage,
                extensions.Count > 0 ? extensions : null);
        }

        var response = new CreateHoldResponse(
            result.HoldId!.Value,
            Utc(result.ExpiresAt!.Value),
            Utc(result.ServerTime ?? DateTime.UtcNow));

        // 201 khi tạo mới, 200 khi replay — cùng resource/result (hop-dong-chung.md:17).
        return result.IdempotentReplay
            ? Results.Ok(response)
            : Results.Created($"/api/booking/holds/{response.HoldId}", response);
    }

    private static async Task<IResult> GetHoldAsync(
        HttpContext http,
        Guid id,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        var hold = await queries.GetHoldAsync(id, actor, ct);
        return hold is null ? BookingProblem.NotFound(http) : Results.Ok(hold);
    }

    private static async Task<IResult> GetQuoteAsync(
        HttpContext http, Guid id, CreateOrderHandler handler,
        ICurrentUserContext currentUser, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);
        var quote = await handler.GetQuoteAsync(id, actor, ct);
        if (!quote.Success)
        {
            if (quote.ErrorCode == BookingErrorCode.HoldNotOwned) return BookingProblem.NotFound(http);
            return BookingProblem.Result(http, quote.ErrorCode ?? BookingErrorCode.Validation, quote.ErrorMessage);
        }
        return Results.Ok(new FeeQuoteResponse(quote.TicketSubtotalMinor!.Value, quote.PlatformFeeMinor!.Value,
            quote.VatOnFeeMinor!.Value, quote.BuyerTotalMinor!.Value, quote.Currency!, quote.FeeBearer!,
            quote.FeePolicyId!.Value, quote.FeePolicyVersion!.Value));
    }

    private static async Task<IResult> CancelHoldAsync(
        HttpContext http,
        Guid id,
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        var logger = loggerFactory.CreateLogger("BookingPublicEndpoints");
        var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<CancelHoldHandler, CancelHoldResult>(
            scopeFactory, handler => handler.HandleAsync(id, actor, ct),
            "booking.cancel_hold", logger, ct);
        if (!result.Success)
        {
            return BookingProblem.Result(http, result.ErrorCode ?? BookingErrorCode.Validation);
        }

        return Results.Ok(new CancelHoldResponse(result.HoldId!.Value, result.Status!.Value.ToString()));
    }

    // ------------------------------------------------------------------
    // Orders
    // ------------------------------------------------------------------

    private static async Task<IResult> CreateOrderAsync(
        HttpContext http,
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Trim().Length < IdempotencyKeyMinLength || key.Length > IdempotencyKeyMaxLength)
        {
            return BookingProblem.Validation(http, "Idempotency-Key header must be 1..255 characters.");
        }

        CreateOrderBody? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<CreateOrderBody>(http.Request.Body, JsonOptions, ct);
        }
        catch (JsonException)
        {
            return BookingProblem.Validation(http, "Request body is not valid JSON.");
        }

        if (body is null || body.HoldId == Guid.Empty)
        {
            return BookingProblem.Validation(http, "holdId is required.");
        }

        var buyer = new BuyerSnapshot(
            body.Buyer?.FullName?.Trim() ?? string.Empty,
            body.Buyer?.Email?.Trim() ?? string.Empty,
            body.Buyer?.Phone?.Trim() ?? string.Empty,
            body.TermsVersion?.Trim() ?? string.Empty);

        var command = new CreateOrderCommand(
            body.HoldId, buyer, body.TermsAccepted, body.AcceptedTotal, key,
            body.AcceptedFeePolicyVersion, body.AcceptedCurrency);
        var logger = loggerFactory.CreateLogger("BookingPublicEndpoints");
        var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<CreateOrderHandler, CreateOrderResult>(
            scopeFactory, handler => handler.HandleAsync(command, actor, ct),
            "booking.create_order", logger, ct);

        if (!result.Success)
        {
            // PriceChanged trả kèm GIÁ MÁY CHỦ, không phải giá client gửi lên: buyer
            // cần thấy đúng amountMinor + currency mới để xác nhận lại.
            var extensions = result.ErrorCode == BookingErrorCode.PriceChanged
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["amountMinor"] = result.AmountMinor,
                    ["currency"] = result.Currency,
                    ["ticketSubtotalMinor"] = result.TicketSubtotalMinor,
                    ["platformFeeMinor"] = result.PlatformFeeMinor,
                    ["vatOnFeeMinor"] = result.VatOnFeeMinor,
                    ["buyerTotalMinor"] = result.BuyerTotalMinor,
                    ["feeBearer"] = result.FeeBearer,
                    ["feePolicyVersion"] = result.FeePolicyVersion
                }
                : null;

            return BookingProblem.Result(http, result.ErrorCode ?? BookingErrorCode.Validation, null, extensions);
        }

        var order = await queries.GetOrderAsync(result.OrderId!.Value, actor, ct);
        if (order is null)
        {
            // Vừa commit xong mà đọc lại không thấy: không giả vờ thành công.
            return BookingProblem.Result(http, BookingErrorCode.IdempotencyReplayUnavailable);
        }

        return result.IdempotentReplay
            ? Results.Ok(order)
            : Results.Created($"/api/booking/orders/{order.OrderId}", order);
    }

    private static async Task<IResult> ListOrdersAsync(
        HttpContext http,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        long? page,
        int? pageSize,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        if (page is > int.MaxValue)
        {
            return Results.BadRequest();
        }

        var safePage = page is < int.MinValue ? int.MinValue : (int?)page;
        return Results.Ok(await queries.ListOrdersAsync(actor, safePage, pageSize, ct));
    }

    private static async Task<IResult> CancelOrderAsync(
        HttpContext http,
        Guid id,
        IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);

        // Lookup is owner-scoped; the handler then locks order → hold and rechecks state
        // inside the cancellation transaction before releasing inventory.
        var order = await queries.GetOrderAsync(id, actor, ct);
        if (order is null) return BookingProblem.NotFound(http);

        var logger = loggerFactory.CreateLogger("BookingPublicEndpoints");
        var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<CancelHoldHandler, CancelHoldResult>(
            scopeFactory, handler => handler.CancelPendingOrderAsync(order.HoldId, actor, ct),
            "booking.cancel_order", logger, ct);
        if (!result.Success)
        {
            if (result.ErrorCode == BookingErrorCode.HoldNotOwned) return BookingProblem.NotFound(http);
            return BookingProblem.Result(http, result.ErrorCode ?? BookingErrorCode.Validation);
        }

        return Results.Ok(new { orderId = id, status = OrderStatus.Expired.ToString() });
    }

    private static async Task<IResult> GetOrderAsync(
        HttpContext http,
        Guid id,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor)
        {
            return BookingProblem.Unauthorized(http);
        }

        var order = await queries.GetOrderAsync(id, actor, ct);
        return order is null ? BookingProblem.NotFound(http) : Results.Ok(order);
    }

    private static async Task<IResult> GetOrderCheckoutAsync(
        HttpContext http, Guid id, BookingQueries queries, ICurrentUserContext currentUser, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);
        var checkout = await queries.GetOrderCheckoutAsync(id, actor, ct);
        return checkout is null ? BookingProblem.NotFound(http) : Results.Ok(checkout);
    }

    private static async Task<IResult> GetOrderReceiptAsync(
        HttpContext http,
        Guid id,
        BookingQueries queries,
        ICurrentUserContext currentUser,
        CancellationToken ct)
    {
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);
        var receipt = await queries.GetPaidOrderReceiptAsync(id, actor, ct);
        if (receipt is null) return BookingProblem.NotFound(http);
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(receipt);
    }

    private static async Task<IResult> GetTransferInstructionsAsync(
        HttpContext http, Guid id, OrderTransferInstructionsQuery query, ICurrentUserContext currentUser, CancellationToken ct)
    {
        // Số tài khoản của ban tổ chức: không để proxy hay trình duyệt giữ lại.
        http.Response.Headers.CacheControl = "no-store";
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);
        var result = await query.GetAsync(id, actor, ct);
        return result.Outcome switch
        {
            OrderTransferInstructionsOutcome.Found => Results.Ok(result.View),
            OrderTransferInstructionsOutcome.NotPayable => BookingProblem.OrderNotPayable(http),
            _ => BookingProblem.NotFound(http),
        };
    }

    private static async Task<IResult> ListPendingCheckoutsAsync(
        HttpContext http, PendingCheckoutQueries queries, ICurrentUserContext currentUser, CancellationToken ct)
    {
        // Đồng hồ giữ chỗ thay đổi từng giây: không để proxy/trình duyệt cache danh sách này.
        http.Response.Headers.CacheControl = "no-store";
        if (currentUser.UserId is not Guid actor) return BookingProblem.Unauthorized(http);
        return Results.Ok(await queries.ListAsync(actor, ct));
    }

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
