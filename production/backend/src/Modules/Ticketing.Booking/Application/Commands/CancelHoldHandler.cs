using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Infrastructure.Persistence;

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
    InventoryDbContext inventoryDb)
{
    public async Task<CancelHoldResult> HandleAsync(
        Guid holdId, Guid actorId, CancellationToken ct)
    {
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);
        uow.Enlist(inventoryDb);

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
                await uow.CommitAsync(ct);
                return CancelHoldResult.Ok(holdId, HoldStatus.Expired);
            }

            await ReleaseHoldInventoryAsync(hold, dbNow, ct);

            hold.Status = HoldStatus.Cancelled;
            await bookingDb.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);
            return CancelHoldResult.Ok(holdId, HoldStatus.Cancelled);
        }
        catch
        {
            await uow.RollbackAsync(ct);
            throw;
        }
    }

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
    /// Trả ghế + capacity GA về kho trong CÙNG transaction của Booking. Điều kiện
    /// "ActiveHoldId = @holdId" / "Released = FALSE" làm thao tác idempotent ở tầng DB:
    /// chạy lần hai không update được dòng nào nên không thể release trùng.
    /// </summary>
    private async Task ReleaseHoldInventoryAsync(Hold hold, DateTime dbNow, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;

        var seatIds = hold.Items
            .Where(i => i.InventoryUnitId.HasValue)
            .Select(i => i.InventoryUnitId!.Value)
            .Distinct()
            .OrderBy(id => id) // ADR-004: thứ tự khóa ổn định
            .ToArray();

        if (seatIds.Length > 0)
        {
            await using var seatCmd = new NpgsqlCommand(
                """
                WITH locked AS MATERIALIZED (
                    SELECT u."Id"
                    FROM "inventory_units" u
                    WHERE u."Id" = ANY(@ids)
                      AND u."ActiveHoldId" = @holdId
                      AND u."Status" = 'Held'
                    ORDER BY u."Id"
                    FOR UPDATE OF u
                )
                UPDATE "inventory_units"
                SET "Status" = 'Available',
                    "ActiveHoldId" = NULL,
                    "HoldExpiresAt" = NULL,
                    "Version" = "Version" + 1
                FROM locked
                WHERE "inventory_units"."Id" = locked."Id"
                """,
                conn, tx);
            seatCmd.Parameters.Add(new NpgsqlParameter<Guid[]>("ids", seatIds));
            seatCmd.Parameters.AddWithValue("holdId", hold.Id);
            await seatCmd.ExecuteNonQueryAsync(ct);
        }

        // GA: đánh dấu Released rồi decrement HeldQuantity gộp theo bucket, một statement CTE
        // để không có khoảng hở state giữa 2 lệnh (cùng pattern sweep trong Inventory).
        await using var gaCmd = new NpgsqlCommand(
            """
            WITH released AS (
                UPDATE "inventory_bucket_holds"
                SET "Released" = TRUE
                WHERE "Id" IN (
                    SELECT h."Id"
                    FROM "inventory_bucket_holds" h
                    WHERE h."HoldId" = @holdId
                      AND h."Released" = FALSE
                      AND h."ExpiresAt" > @dbNow
                    ORDER BY h."BucketId", h."Id"
                    FOR UPDATE
                )
                RETURNING "BucketId", "Quantity"
            ), agg AS (
                SELECT "BucketId", SUM("Quantity")::int AS qty
                FROM released
                GROUP BY "BucketId"
            ), locked_buckets AS MATERIALIZED (
                SELECT b."Id"
                FROM "inventory_buckets" b
                JOIN agg a ON a."BucketId" = b."Id"
                ORDER BY b."Id"
                FOR UPDATE OF b
            ), decremented AS (
                UPDATE "inventory_buckets" b
                SET "HeldQuantity" = b."HeldQuantity" - agg.qty,
                    "Version" = b."Version" + 1
                FROM agg
                JOIN locked_buckets l ON l."Id" = agg."BucketId"
                WHERE b."Id" = agg."BucketId"
                  AND b."HeldQuantity" >= agg.qty
                RETURNING b."Id"
            )
            SELECT COUNT(*) FROM decremented;
            """,
            conn, tx);
        gaCmd.Parameters.AddWithValue("holdId", hold.Id);
        gaCmd.Parameters.AddWithValue("dbNow", dbNow);
        await gaCmd.ExecuteNonQueryAsync(ct);
    }
}
