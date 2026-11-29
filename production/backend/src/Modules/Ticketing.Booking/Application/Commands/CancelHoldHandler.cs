using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Booking.Application.Commands;

public sealed record CancelHoldResult(
    bool Success,
    Guid? HoldId = null,
    HoldStatus? Status = null,
    BookingErrorCode? ErrorCode = null)
{
    public static CancelHoldResult Ok(Guid holdId, HoldStatus status) => new(true, holdId, status);

    public static CancelHoldResult Fail(BookingErrorCode code) => new(false, ErrorCode: code);
}

/// <summary>
/// Hủy hold chủ động — idempotent, giải phóng inventory ĐÚNG MỘT LẦN.
///
/// Ma trận trạng thái (đã chốt, áp dụng cho cả lặp lại lẫn hold hết hạn):
///   - Hold thuộc actor khác / không tồn tại ......... 404 (không tiết lộ tồn tại)
///   - Hold đã Converted, hoặc đã có order sống .... 409 ORDER_ALREADY_CREATED
///   - Hold đã Cancelled ........................... 200 { status: "Cancelled" }, KHÔNG release lần 2
///   - Hold quá deadline (effectiveStatus Expired).. 200 { status: "Expired" }, KHÔNG release
///       (expiry sweep sở hữu việc release theo HoldExpiresAt — release thêm ở đây sẽ
///        trả cùng một inventory cho hai hold, tức bán quá số)
///   - Hold Active còn hạn .......................... release + Cancelled, 200
///
/// Thứ tự khóa: order trước hold, rồi seat IDs và GA buckets tăng dần — cùng thứ tự
/// với settlement. Lock hold cũng bảo đảm hai DELETE đồng thời chỉ release một lần.
/// </summary>
public sealed class CancelHoldHandler(
    ICrossModuleUnitOfWork uow,
    BookingDbContext bookingDb,
    IInventoryReservationService inventory)
{
    public Task<CancelHoldResult> HandleAsync(Guid holdId, Guid actorId, CancellationToken ct) =>
        HandleAsync(holdId, actorId, allowPendingOrderCancellation: false, ct);

    public Task<CancelHoldResult> CancelPendingOrderAsync(Guid holdId, Guid actorId, CancellationToken ct) =>
        HandleAsync(holdId, actorId, allowPendingOrderCancellation: true, ct);

    private async Task<CancelHoldResult> HandleAsync(
        Guid holdId, Guid actorId, bool allowPendingOrderCancellation, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);

        try
        {
            // Settlement locks order before hold; follow the same order so a cancel racing
            // a successful webhook cannot deadlock or overwrite the winning state.
            await TryLockOrderForHoldAsync(holdId, ct);

            if (!await TryLockHoldAsync(holdId, actorId, ct))
            {
                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.HoldNotOwned);
            }

            var hold = await bookingDb.Holds
                .Include(h => h.Items)
                .FirstOrDefaultAsync(h => h.Id == holdId, ct);
            if (hold is null)
            {
                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.HoldNotOwned);
            }

            var order = await bookingDb.Orders.SingleOrDefaultAsync(o => o.HoldId == holdId, ct);
            if (order?.Status == OrderStatus.PendingPayment && order.ExpiresAt <= dbNow)
                order.Status = OrderStatus.Expired;

            if (order?.Status == OrderStatus.PendingPayment && allowPendingOrderCancellation)
            {
                order.Status = OrderStatus.Expired;
                await ReleaseHoldInventoryAsync(hold, dbNow, ct);
                hold.Status = HoldStatus.Cancelled;
                await bookingDb.SaveChangesAsync(ct);
                await ReleaseExpiredOrderAllocationsAsync(order, dbNow, ct);
                await uow.CommitAsync(ct);
                return CancelHoldResult.Ok(holdId, HoldStatus.Cancelled);
            }

            // A still-payable/paid order owns this hold. A stale PendingPayment row is
            // changed to Expired under its row lock and no longer blocks the effective state.
            if (order?.Status is OrderStatus.Paid or OrderStatus.RefundPending or OrderStatus.LateSuccessRefundPending or OrderStatus.Refunded
                || order?.Status == OrderStatus.PendingPayment)
            {
                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            if (hold.Status == HoldStatus.Converted)
            {
                if (order?.Status == OrderStatus.Expired && hold.ExpiresAt <= dbNow)
                {
                    hold.Status = HoldStatus.Expired;
                    await bookingDb.SaveChangesAsync(ct);
                    await ReleaseExpiredOrderAllocationsAsync(order, dbNow, ct);
                    await uow.CommitAsync(ct);
                    return CancelHoldResult.Ok(holdId, HoldStatus.Expired);
                }

                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            if (hold.Status == HoldStatus.Cancelled)
            {
                // Đã hủy ở lần trước: trả hiện trạng, tuyệt đối không release lần hai.
                if (order?.Status == OrderStatus.Expired)
                {
                    await bookingDb.SaveChangesAsync(ct);
                    await ReleaseExpiredOrderAllocationsAsync(order, dbNow, ct);
                    await uow.CommitAsync(ct);
                }
                else
                {
                    await uow.RollbackAsync(ct);
                }
                return CancelHoldResult.Ok(holdId, HoldStatus.Cancelled);
            }

            if (hold.ExpiresAt <= dbNow)
            {
                // Quá deadline: chỉ chốt trạng thái, KHÔNG đụng inventory. Sweep
                // (ReleaseExpiredBatchAsync / ReleaseExpiredGaBatchAsync) đã và sẽ release
                // theo HoldExpiresAt/ExpiresAt — release thêm ở đây là double-release.
                hold.Status = HoldStatus.Expired;
                await bookingDb.SaveChangesAsync(ct);
                await ReleaseExpiredOrderAllocationsAsync(order, dbNow, ct);
                await uow.CommitAsync(ct);
                return CancelHoldResult.Ok(holdId, HoldStatus.Expired);
            }

            await ReleaseHoldInventoryAsync(hold, dbNow, ct);

            hold.Status = HoldStatus.Cancelled;
            await bookingDb.SaveChangesAsync(ct);
            await ReleaseExpiredOrderAllocationsAsync(order, dbNow, ct);
            await uow.CommitAsync(ct);
            return CancelHoldResult.Ok(holdId, HoldStatus.Cancelled);
        }
        catch
        {
            await uow.RollbackAsync(ct);
            throw;
        }
    }

    private Task ReleaseExpiredOrderAllocationsAsync(Order? order, DateTime dbNow, CancellationToken ct)
        => order?.Status == OrderStatus.Expired
            ? bookingDb.OrderItemSeatAllocations
                .Where(a => a.ReleasedAt == null
                    && bookingDb.OrderItems.Any(i => i.Id == a.OrderItemId && i.OrderId == order.Id))
                .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.ReleasedAt, dbNow), ct)
            : Task.CompletedTask;

    private async Task<bool> TryLockHoldAsync(Guid holdId, Guid actorId, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using var cmd = new NpgsqlCommand(
            """SELECT "Id" FROM "holds" WHERE "Id" = @id AND "ActorId" = @actorId FOR UPDATE""",
            conn, uow.Transaction);
        cmd.Parameters.AddWithValue("id", holdId);
        cmd.Parameters.AddWithValue("actorId", actorId);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private async Task TryLockOrderForHoldAsync(Guid holdId, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using var cmd = new NpgsqlCommand(
            "SELECT \"Id\" FROM \"orders\" WHERE \"HoldId\" = @holdId FOR UPDATE",
            conn, uow.Transaction);
        cmd.Parameters.AddWithValue("holdId", holdId);
        await cmd.ExecuteScalarAsync(ct);
    }

    /// <summary>
    /// Yêu cầu Inventory giải phóng ghế và capacity GA trong transaction hiện tại.
    /// </summary>
    private async Task ReleaseHoldInventoryAsync(Hold hold, DateTime dbNow, CancellationToken ct)
    {
        await inventory.ReleaseHoldAsync(hold.Id, dbNow, ct);
    }
}
