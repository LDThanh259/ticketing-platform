using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Booking.Api;

/// <summary>
/// F1b bản tối giản — endpoint nội bộ xác nhận hold (chốt bán) dùng tạm cho
/// vận hành thủ công/thanh toán offline trong khi nhánh Payment→Order đầy đủ
/// (ConvertHoldToOrderCommand + webhook consumer) chưa được xây.
///
/// An toàn:
///   - [Authorize]: bắt buộc đã đăng nhập; audit log ghi actor mỗi lần gọi.
///   - Idempotent tự nhiên: hold không ở trạng thái Active -> 409, không double-sell.
///   - Chuyển Held→Sold và Hold Active→Converted trong CÙNG transaction
///     xuyên module (ADR-006) — fail một nửa là rollback cả hai phía.
///
/// Hardening TODO (trước khi mở public flow): siết policy role Admin/internal,
/// thêm rate-limit riêng cho route /internal/*.
/// </summary>
public static class BookingInternalEndpoints
{
    public static IEndpointRouteBuilder MapBookingInternalEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/holds/{holdId:guid}/confirm", async Task<IResult> (
            Guid holdId,
            ICrossModuleUnitOfWork uow,
            BookingDbContext bookingDb,
            InventoryDbContext inventoryDb,
            IInventoryReservationService inventory,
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
                    return Results.Json(new { error = "hold_not_found", holdId },
                        statusCode: StatusCodes.Status404NotFound);
                }

                if (hold.Status != HoldStatus.Active)
                {
                    await uow.RollbackAsync(ct);
                    return Results.Json(new { error = "hold_not_active", holdId, status = hold.Status.ToString() },
                        statusCode: StatusCodes.Status409Conflict);
                }

                if (hold.ExpiresAt <= dbNow)
                {
                    // Hold đã hết hạn — không confirm; worker sweep sẽ reclaim ghế.
                    await uow.RollbackAsync(ct);
                    return Results.Json(new { error = "hold_expired", holdId, expiresAt = hold.ExpiresAt },
                        statusCode: StatusCodes.Status409Conflict);
                }

                // Held→Sold trên inventory (notify đi kèm — NOTIFY transactional nên
                // chỉ deliver khi transaction này commit).
                await inventory.MarkSoldAsync(holdId, dbNow, ct);

                hold.Status = HoldStatus.Converted;
                await bookingDb.SaveChangesAsync(ct);

                await uow.CommitAsync(ct);

                // Audit log — ai chốt hold nào, lúc nào (yêu cầu của F1b bản tối giản)
                logger.LogInformation(
                    "AUDIT hold-confirm: hold={HoldId} actor={ActorId} items={ItemCount} at={At:O}",
                    holdId, actor, hold.Items.Count, dbNow);

                return Results.Ok(new { holdId, status = HoldStatus.Converted.ToString(), confirmedAt = dbNow });
            }
            catch
            {
                await uow.RollbackAsync(ct);
                throw;
            }
        })
        .RequireAuthorization()
        .WithName("ConfirmHoldInternal")
        .WithTags("Internal");

        return app;
    }
}

/// <summary>Marker cho category logger của audit confirm.</summary>
public sealed class BookingInternalLog;
