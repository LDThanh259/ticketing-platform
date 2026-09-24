using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Booking.Application.Commands;

/// <summary>
/// Tạo Hold: validate → idempotency check (ADR-008) → transaction chung Inventory+Booking (ADR-006)
/// → giữ ghế/GA → ghi Hold + complete idempotency record.
/// All-or-nothing: bất kỳ bước nào fail → rollback toàn bộ, không giữ sót ghế.
/// </summary>
public sealed class CreateHoldHandler(
    ICrossModuleUnitOfWork uow,
    IInventoryReservationService inventory,
    ICatalogTicketTypeReader catalogReader,
    IShowAccessibilityChecker showAccessibility,
    BookingDbContext bookingDb,
    InventoryDbContext inventoryDb,
    ILogger<CreateHoldHandler> logger)
{
    /// <summary>Thời gian giữ chỗ mặc định (phút).</summary>
    public static readonly TimeSpan DefaultHoldTtl = TimeSpan.FromMinutes(15);

    /// <summary>Thời gian giữ idempotency record (24h — ADR-008).</summary>
    public static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);

    /// <summary>Scope idempotency cho luồng tạo Hold.</summary>
    public const string IdempotencyScope = "holds:create";

    public async Task<CreateHoldResult> HandleAsync(
        CreateHoldRequest request, Guid actorId, CancellationToken ct)
    {
        // Inventory can outlive a cancelled show; re-check Catalog before holding stock.
        if (!await showAccessibility.IsSubscribableAsync(request.ShowId, ct))
            return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, "Show is no longer available");

        // 1. Validate trùng Seat → reject
        var seatIds = request.Seats.Select(s => s.InventoryUnitId).ToList();
        if (seatIds.Distinct().Count() != seatIds.Count)
            return CreateHoldResult.Fail(BookingErrorCode.DuplicateSeatInRequest, "Duplicate seat in request");

        // 2. Gộp trùng GaItem theo BucketId (ADR-003)
        var mergedGaItems = request.GaItems
            .GroupBy(g => g.BucketId)
            .Select(g => new GaHoldRequest(g.Key, g.Sum(x => x.Quantity)))
            .Where(g => g.Quantity > 0)
            .ToList();

        // 3. Map ghế → TicketTypeId (từ Inventory — cùng module), gom TicketTypeIds để validate
        var seatTicketTypeIds = await ResolveSeatTicketTypeIdsAsync(request.ShowId, seatIds, ct);
        if (seatTicketTypeIds is null)
            return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable, "Seat not found in inventory");

        // Map GA bucket → TicketTypeId (Inventory)
        var gaTicketTypeIds = await ResolveGaTicketTypeIdsAsync(request.ShowId, mergedGaItems, ct);

        // Validate min/max order theo TicketType (đọc từ Catalog)
        var allTicketTypeIds = seatTicketTypeIds.Values
            .Concat(gaTicketTypeIds.Values)
            .Distinct()
            .ToArray();

        if (allTicketTypeIds.Length > 0)
        {
            var ticketTypes = await catalogReader.GetBatchByIdsAsync(allTicketTypeIds, ct);
            var now = DateTime.UtcNow;

            // Validate từng ghế theo MinPerOrder/MaxPerOrder của TicketType
            foreach (var seatId in seatIds)
            {
                var ttId = seatTicketTypeIds[seatId];
                if (!ticketTypes.TryGetValue(ttId, out var tt) || !tt.IsActive || !WithinSaleWindow(tt, now))
                    return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, $"TicketType {ttId} not active");
                // Mỗi ghế = 1 vé — nằm trong Min/Max mặc định (1..N); nếu MaxPerOrder < số ghế request → reject
                var seatCountForType = seatTicketTypeIds.Values.Count(id => id == ttId);
                if (tt.MaxPerOrder is not null && seatCountForType > tt.MaxPerOrder.Value)
                    return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange, "Seat count exceeds MaxPerOrder");
            }

            // Validate GA theo MinPerOrder/MaxPerOrder
            foreach (var ga in mergedGaItems)
            {
                if (!gaTicketTypeIds.TryGetValue(ga.BucketId, out var ttId)
                    || !ticketTypes.TryGetValue(ttId, out var tt)
                    || !tt.IsActive || !WithinSaleWindow(tt, now))
                    return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, $"TicketType {ttId} not active");

                var min = tt.MinPerOrder ?? 1;
                var max = tt.MaxPerOrder ?? int.MaxValue;
                if (ga.Quantity < min || ga.Quantity > max)
                    return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange,
                        $"GA quantity {ga.Quantity} out of range [{min}, {max}]");
            }
        }

        // 4. Transaction chung Inventory + Booking (ADR-006)
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);
        uow.Enlist(inventoryDb);

        var holdId = Guid.NewGuid();
        DateTime expiresAt;
        ReserveSeatsResult? seatResult = null;

        try
        {
            // 5. Idempotency check (ADR-008) — trong cùng transaction, FOR UPDATE lock
            string? keyHash = null;
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                keyHash = ComputeHash(request.IdempotencyKey);
                var idemResult = await CheckOrInsertIdempotencyAsync(
                    actorId, keyHash, request.RequestFingerprint, dbNow, ct);

                if (idemResult is not null)
                {
                    // replay / conflict / processing — không tạo Hold mới.
                    // Đóng transaction rõ ràng thay vì trông cậy dispose (NEN_TANG-005).
                    await uow.RollbackAsync(ct);
                    return idemResult;
                }
            }

            expiresAt = dbNow.Add(DefaultHoldTtl);

            // 6. Giữ ghế — all-or-nothing
            if (seatIds.Count > 0)
            {
                var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
                var tx = uow.Transaction;
                seatResult = await inventory.TryHoldSeatsAsync(
                    request.ShowId, seatIds, holdId, expiresAt, dbNow, conn, tx, ct);
                if (!seatResult.Success)
                {
                    await uow.RollbackAsync(ct);
                    return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable,
                        $"Seat unavailable ({seatResult.ReservedCount}/{seatResult.RequestedCount} held)");
                }
            }

            // 7. Giữ GA capacity — all-or-nothing
            foreach (var ga in mergedGaItems)
            {
                var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
                var tx = uow.Transaction;
                var gaResult = await inventory.TryHoldGaCapacityAsync(
                    request.ShowId, ga.BucketId, ga.Quantity, holdId, expiresAt, dbNow, conn, tx, ct);
                if (!gaResult.Success)
                {
                    await uow.RollbackAsync(ct);
                    return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable,
                        $"GA unavailable, available={gaResult.Available}");
                }
            }

            // 8. Ghi Hold + HoldItems vào bookingDb (cùng transaction)
            var hold = new Hold
            {
                Id = holdId,
                ShowId = request.ShowId,
                ActorId = actorId,
                Status = HoldStatus.Active,
                ExpiresAt = expiresAt,
                IdempotencyKey = request.IdempotencyKey,
                CreatedAt = dbNow,
                Items = new List<HoldItem>()
            };

            foreach (var seatId in seatIds)
            {
                hold.Items.Add(new HoldItem
                {
                    Id = Guid.NewGuid(),
                    HoldId = holdId,
                    InventoryUnitId = seatId,
                    Quantity = 1
                });
            }

            foreach (var ga in mergedGaItems)
            {
                hold.Items.Add(new HoldItem
                {
                    Id = Guid.NewGuid(),
                    HoldId = holdId,
                    BucketId = ga.BucketId,
                    Quantity = ga.Quantity
                });
            }

            bookingDb.Holds.Add(hold);
            await bookingDb.SaveChangesAsync(ct);

            // 9. Complete idempotency record (cùng transaction, cùng commit)
            if (keyHash is not null)
            {
                await CompleteIdempotencyAsync(actorId, keyHash, holdId, ct);
            }

            await uow.CommitAsync(ct);
        }
        catch
        {
            // NEN_TANG-005: rollback chỉ có hiệu lực khi transaction còn hoạt động;
            // nếu lỗi xảy ra SAU commit (vd notification), rollback là no-op.
            await uow.RollbackAsync(ct);
            throw;
        }

        // 10. Notify realtime SAU commit, NGOÀI try/catch transaction (NEN_TANG-005).
        // Không gọi notifier trong transaction — await sau UPDATE trước commit
        // phá row-lock serialization (over-booking 20/20). Lỗi notify là best-effort:
        // hold đã commit, không được biến request thành lỗi.
        if (seatResult?.Success == true && seatResult.Versions is { } versions)
        {
            try
            {
                await inventory.NotifySeatHoldAsync(request.ShowId, versions, expiresAt, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Seat-hold notification failed after commit for hold {HoldId} (show {ShowId}); availability will resync.",
                    holdId, request.ShowId);
            }
        }

        return CreateHoldResult.Ok(holdId, expiresAt);
    }

    private static bool WithinSaleWindow(TicketTypeValidationDto tt, DateTime now) =>
        (!tt.SalesStartAt.HasValue || now >= tt.SalesStartAt.Value.ToUniversalTime())
        && (!tt.SalesEndAt.HasValue || now < tt.SalesEndAt.Value.ToUniversalTime());

    // ------------------------------------------------------------------
    // Idempotency (ADR-008) — chạy trên shared connection/transaction của UoW
    // ------------------------------------------------------------------

    private async Task<CreateHoldResult?> CheckOrInsertIdempotencyAsync(
        Guid actorId, string keyHash, string? requestFingerprint, DateTime dbNow, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;

        // BƯỚC 1 — Serialise bằng advisory lock KHÔNG blocking.
        // 2 request cùng key chạy đồng thời: cả 2 đều không thấy row (chưa commit, READ COMMITTED
        // không thấy row uncommitted) → cả 2 cùng insert sẽ đụng unique index. Advisory lock
        // (hash theo scope:actor:key) đảm bảo chỉ 1 request đi tiếp; request kia nhận false
        // NGAY LẬP TỨC (không chờ) → trả lỗi retryable như ADR-008 yêu cầu.
        await using var lockCmd = new NpgsqlCommand(
            """
            SELECT pg_try_advisory_xact_lock(hashtext(@lockKey)::bigint)
            """,
            conn, tx);
        lockCmd.Parameters.AddWithValue("lockKey", $"{IdempotencyScope}:{actorId}:{keyHash}");
        var lockAcquired = (bool)(await lockCmd.ExecuteScalarAsync(ct))!;

        if (!lockAcquired)
        {
            // Request khác đang xử lý key này — retryable, KHÔNG block
            return CreateHoldResult.Fail(BookingErrorCode.ConcurrentModification,
                "Request with this idempotency key is still processing; retry shortly");
        }

        // BƯỚC 2 — Giữ lock rồi mới đọc row (không cần FOR UPDATE: không ai khác đang ghi key này).
        IdempotencyRecord? existing = null;
        await using (var cmd = new NpgsqlCommand(
            """
            SELECT "Id", "Scope", "ActorId", "KeyHash", "RequestFingerprint", "Status", "ResourceId", "ResponseStatus", "CreatedAt", "ExpiresAt"
            FROM "booking_idempotency_records"
            WHERE "Scope" = @scope AND "ActorId" = @actorId AND "KeyHash" = @keyHash
            """,
            conn, tx))
        {
            cmd.Parameters.AddWithValue("scope", IdempotencyScope);
            cmd.Parameters.AddWithValue("actorId", actorId);
            cmd.Parameters.AddWithValue("keyHash", keyHash);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                existing = new IdempotencyRecord
                {
                    Id = reader.GetGuid(0),
                    Scope = reader.GetString(1),
                    ActorId = reader.GetGuid(2),
                    KeyHash = reader.GetString(3),
                    RequestFingerprint = reader.GetString(4),
                    Status = Enum.Parse<IdempotencyStatus>(reader.GetString(5)),
                    ResourceId = reader.IsDBNull(6) ? null : reader.GetGuid(6),
                    ResponseStatus = reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    CreatedAt = reader.GetDateTime(8),
                    ExpiresAt = reader.GetDateTime(9)
                };
            }
        }

        if (existing is not null)
        {
            // Fingerprint khác → key bị tái sử dụng với request khác
            if (!string.IsNullOrWhiteSpace(requestFingerprint)
                && existing.RequestFingerprint != requestFingerprint)
            {
                return CreateHoldResult.Fail(BookingErrorCode.IdempotencyKeyReused,
                    "Idempotency key reused with different request");
            }

            // Completed + có resource_id → trả thẳng kết quả cũ (idempotent replay)
            if (existing.Status == IdempotencyStatus.Completed && existing.ResourceId.HasValue)
            {
                return CreateHoldResult.Replay(existing.ResourceId.Value, existing.ExpiresAt);
            }

            // Processing → đang xử lý, yêu cầu client retry sau
            if (existing.Status == IdempotencyStatus.Processing)
            {
                return CreateHoldResult.Fail(BookingErrorCode.ConcurrentModification,
                    "Request with this idempotency key is still processing; retry shortly");
            }
        }

        // BƯỚC 3 — Chưa tồn tại → insert record Processing. Không thể đụng unique index vì
        // request cùng key khác đã bị chặn ở advisory lock (BƯỚC 1). Transaction này commit
        // với status Completed (hoặc rollback toàn bộ) — không bao giờ commit dạng Processing.
        if (existing is null)
        {
            await using var insertCmd = new NpgsqlCommand(
                """
                INSERT INTO "booking_idempotency_records"
                    ("Id", "Scope", "ActorId", "KeyHash", "RequestFingerprint", "Status", "CreatedAt", "ExpiresAt")
                VALUES (@id, @scope, @actorId, @keyHash, @fingerprint, 'Processing', @createdAt, @expiresAt)
                """,
                conn, tx);
            insertCmd.Parameters.AddWithValue("id", Guid.NewGuid());
            insertCmd.Parameters.AddWithValue("scope", IdempotencyScope);
            insertCmd.Parameters.AddWithValue("actorId", actorId);
            insertCmd.Parameters.AddWithValue("keyHash", keyHash);
            insertCmd.Parameters.AddWithValue("fingerprint", (object?)requestFingerprint ?? DBNull.Value);
            insertCmd.Parameters.AddWithValue("createdAt", dbNow);
            insertCmd.Parameters.AddWithValue("expiresAt", dbNow.Add(IdempotencyRetention));
            await insertCmd.ExecuteNonQueryAsync(ct);
        }

        return null; // tiếp tục tạo hold
    }

    private async Task CompleteIdempotencyAsync(Guid actorId, string keyHash, Guid holdId, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE "booking_idempotency_records"
            SET "Status" = 'Completed', "ResourceId" = @resourceId, "ResponseStatus" = 201
            WHERE "Scope" = @scope AND "ActorId" = @actorId AND "KeyHash" = @keyHash
            """,
            conn, tx);
        cmd.Parameters.AddWithValue("scope", IdempotencyScope);
        cmd.Parameters.AddWithValue("actorId", actorId);
        cmd.Parameters.AddWithValue("keyHash", keyHash);
        cmd.Parameters.AddWithValue("resourceId", holdId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>Map InventoryUnitId → TicketTypeId. Trả null nếu có ghế không thuộc show.</summary>
    private async Task<Dictionary<Guid, Guid>?> ResolveSeatTicketTypeIdsAsync(
        Guid showId, IReadOnlyList<Guid> seatIds, CancellationToken ct)
    {
        if (seatIds.Count == 0) return new Dictionary<Guid, Guid>();

        var rows = await inventoryDb.InventoryUnits
            .AsNoTracking()
            .Where(u => u.ShowId == showId && seatIds.Contains(u.Id))
            .Select(u => new { u.Id, u.TicketTypeId })
            .ToListAsync(ct);

        if (rows.Count != seatIds.Distinct().Count())
            return null; // có ghế không thuộc show

        return rows.ToDictionary(r => r.Id, r => r.TicketTypeId);
    }

    /// <summary>Map BucketId → TicketTypeId (từ Inventory). Trả rỗng nếu không có GA items.</summary>
    private async Task<Dictionary<Guid, Guid>> ResolveGaTicketTypeIdsAsync(
        Guid showId, IReadOnlyList<GaHoldRequest> gaItems, CancellationToken ct)
    {
        if (gaItems.Count == 0) return new Dictionary<Guid, Guid>();

        var bucketIds = gaItems.Select(g => g.BucketId).ToArray();
        var rows = await inventoryDb.InventoryBuckets
            .AsNoTracking()
            .Where(b => b.ShowId == showId && bucketIds.Contains(b.Id))
            .Select(b => new { b.Id, b.TicketTypeId })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.Id, r => r.TicketTypeId);
    }
}
