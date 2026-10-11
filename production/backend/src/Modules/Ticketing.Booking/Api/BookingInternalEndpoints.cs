using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Booking.Api;

/// <summary>
/// F1b bản tối giản — endpoint nội bộ xác nhận hold (chốt bán) dùng tạm cho
/// vận hành thủ công/thanh toán offline trong khi nhánh Payment→Order đầy đủ
/// (ConvertHoldToOrderCommand + webhook consumer) chưa được xây.
///
/// An toàn (đã hardening):
///   - Policy "Admin" (RequireRole "admin" — đăng ký trong IdentityModuleExtensions):
///     account thường KHÔNG gọi được.
///   - Rate limit 2 lớp (Program.cs AddRateLimiter): 20 req/phút theo actor,
///     120 req/giờ theo IP — dùng built-in ASP.NET Core RateLimiter.
///   - Audit log đầy đủ: actor + IP nguồn + holdId + kết quả (endpoint tài chính).
///   - Network-level (lớp ngoài cùng, cấu hình deployment): FE nginx trả 404 cho
///     /internal/*; compose bind backend port vào loopback; production ingress phải
///     chặn /internal/* từ bên ngoài VPC — không dựa hoàn toàn vào auth ở code.
///   - Idempotent tự nhiên: hold không ở trạng thái Active -> 409, không double-sell.
///   - Chặn chốt sau khi hủy: hold còn hạn nhưng suất đã đóng/hủy -> 409
///     (IShowAccessibilityChecker, cùng cổng chặn mà CreateHold dùng).
///   - Chuyển Held→Sold và Hold Active→Converted trong CÙNG transaction
///     xuyên module (ADR-006) — fail một nửa là rollback cả hai phía.
/// </summary>
public static class BookingInternalEndpoints
{
    public static IEndpointRouteBuilder MapBookingInternalEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/holds/{holdId:guid}/confirm", async Task<IResult> (
            Guid holdId,
            HttpContext httpContext,
            ICrossModuleUnitOfWork uow,
            BookingDbContext bookingDb,
            InventoryDbContext inventoryDb,
            IInventoryReservationService inventory,
            IShowAccessibilityChecker showAccessibility,
            ICurrentUserContext currentUser,
            ILogger<BookingInternalLog> logger,
            CancellationToken ct) =>
        {
            var actor = currentUser.UserId;
            if (actor is null)
            {
                return Results.Json(
                    new { error = "unauthenticated" }, statusCode: StatusCodes.Status401Unauthorized);
            }

            // Audit context — endpoint tài chính: ghi đủ actor + IP nguồn + holdId + kết quả
            var sourceIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            var dbNow = await uow.BeginAsync(ct);
            uow.Enlist(bookingDb);
            uow.Enlist(inventoryDb);

            try
            {
                var hold = await bookingDb.Holds
                    .Include(h => h.Items)
                    .FirstOrDefaultAsync(h => h.Id == holdId, ct);

                if (hold is null)
                {
                    await uow.RollbackAsync(ct);
                    logger.LogWarning(
                        "AUDIT hold-confirm: result=not_found hold={HoldId} actor={ActorId} ip={SourceIp}",
                        holdId, actor, sourceIp);
                    return Results.Json(new { error = "hold_not_found", holdId },
                        statusCode: StatusCodes.Status404NotFound);
                }

                if (hold.Status != HoldStatus.Active)
                {
                    await uow.RollbackAsync(ct);
                    logger.LogWarning(
                        "AUDIT hold-confirm: result=not_active hold={HoldId} actor={ActorId} ip={SourceIp} status={Status}",
                        holdId, actor, sourceIp, hold.Status.ToString());
                    return Results.Json(new { error = "hold_not_active", holdId, status = hold.Status.ToString() },
                        statusCode: StatusCodes.Status409Conflict);
                }

                if (hold.ExpiresAt <= dbNow)
                {
                    // Hold đã hết hạn — không confirm; worker sweep sẽ reclaim ghế.
                    await uow.RollbackAsync(ct);
                    logger.LogWarning(
                        "AUDIT hold-confirm: result=expired hold={HoldId} actor={ActorId} ip={SourceIp} expiresAt={ExpiresAt:O}",
                        holdId, actor, sourceIp, hold.ExpiresAt);
                    return Results.Json(new { error = "hold_expired", holdId, expiresAt = hold.ExpiresAt },
                        statusCode: StatusCodes.Status409Conflict);
                }

                // Hold tạo trước khi hủy không được chốt sau khi suất đóng/hủy —
                // cùng contract mà CreateHold dùng, đọc ngoài transaction Booking
                // (như đã chấp nhận ở luồng tạo hold).
                if (!await showAccessibility.IsSubscribableAsync(hold.ShowId, ct))
                {
                    await uow.RollbackAsync(ct);
                    logger.LogWarning(
                        "AUDIT hold-confirm: result=show_unavailable hold={HoldId} actor={ActorId} ip={SourceIp} show={ShowId}",
                        holdId, actor, sourceIp, hold.ShowId);
                    return Results.Json(new { error = "show_unavailable", holdId, showId = hold.ShowId },
                        statusCode: StatusCodes.Status409Conflict);
                }

                // Held→Sold trên inventory (notify đi kèm — NOTIFY transactional nên
                // chỉ deliver khi transaction này commit). Bucket_hold tương ứng cũng
                // được đánh dấu Released trong cùng SaveChanges (F1-GA fix).
                var seatIds = hold.Items
                    .Where(i => i.InventoryUnitId.HasValue)
                    .Select(i => i.InventoryUnitId!.Value)
                    .ToArray();
                var bucketQuantities = hold.Items
                    .Where(i => i.BucketId.HasValue)
                    .GroupBy(i => i.BucketId!.Value)
                    .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
                await inventory.MarkSoldAsync(holdId, dbNow, seatIds, bucketQuantities, ct);

                hold.Status = HoldStatus.Converted;
                await bookingDb.SaveChangesAsync(ct);

                await uow.CommitAsync(ct);

                logger.LogInformation(
                    "AUDIT hold-confirm: result=ok hold={HoldId} actor={ActorId} ip={SourceIp} items={ItemCount} at={At:O}",
                    holdId, actor, sourceIp, hold.Items.Count, dbNow);

                return Results.Ok(new { holdId, status = HoldStatus.Converted.ToString(), confirmedAt = dbNow });
            }
            catch (InvalidOperationException ex)
            {
                await uow.RollbackAsync(ct);
                logger.LogWarning(
                    ex,
                    "AUDIT hold-confirm: result=inventory_conflict hold={HoldId} actor={ActorId} ip={SourceIp}",
                    holdId, actor, sourceIp);
                return Results.Json(new { error = "hold_inventory_conflict", holdId },
                    statusCode: StatusCodes.Status409Conflict);
            }
            catch
            {
                await uow.RollbackAsync(ct);
                throw;
            }
        })
        .RequireAuthorization("Admin")
        .RequireRateLimiting("internal-confirm")
        .RequireRateLimiting("internal-confirm-ip")
        .WithName("ConfirmHoldInternal")
        .WithTags("Internal");

        return app;
    }
}

/// <summary>Marker cho category logger của audit confirm.</summary>
public sealed class BookingInternalLog;
