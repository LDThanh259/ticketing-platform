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
/// Thứ tự khóa (hop-dong-chung.md:36): lock hold trước, rồi units theo Id tăng dần —
/// cùng thứ tự với CreateHold và PaymentSettlementService nên không deadlock.
/// Lock hold cũng là thứ bảo đảm hai DELETE đồng thời chỉ release đúng một lần.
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

            if (hold.Status == HoldStatus.Converted)
            {
                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            // Order còn sống (đang chờ/đã trả tiền) thì suất ghế là của luồng thanh toán —
            // hủy hold lúc này sẽ lấy mất hàng của order.
            if (await bookingDb.Orders.AnyAsync(
                    o => o.HoldId == holdId
                        && (o.Status == OrderStatus.PendingPayment
                            || o.Status == OrderStatus.Paid
                            || o.Status == OrderStatus.LateSuccessRefundPending
                            || o.Status == OrderStatus.Refunded), ct))
            {
                await uow.RollbackAsync(ct);
                return CancelHoldResult.Fail(BookingErrorCode.OrderAlreadyCreated);
            }

            if (hold.Status == HoldStatus.Cancelled)
            {
                // Đã hủy ở lần trước: trả hiện trạng, tuyệt đối không release lần hai.
                await uow.RollbackAsync(ct);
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
                UPDATE "inventory_units"
                SET "Status" = 'Available',
                    "ActiveHoldId" = NULL,
                    "HoldExpiresAt" = NULL,
                    "Version" = "Version" + 1
                WHERE "Id" = ANY(@ids)
                  AND "ActiveHoldId" = @holdId
                  AND "Status" = 'Held'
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
            ), decremented AS (
                UPDATE "inventory_buckets" b
                SET "HeldQuantity" = b."HeldQuantity" - agg.qty,
                    "Version" = b."Version" + 1
                FROM agg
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
