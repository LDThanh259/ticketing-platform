using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Application;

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
    IInventoryItemMetadataReader inventoryMetadata,
    BookingDbContext bookingDb,
    BookingIdempotencyStore idempotency,
    ILogger<CreateHoldHandler> logger)
{
    /// <summary>Thời gian giữ chỗ mặc định (phút).</summary>
    public static readonly TimeSpan DefaultHoldTtl = TimeSpan.FromMinutes(15);

    /// <summary>Thời gian giữ idempotency record (24h — ADR-008).</summary>
    public static readonly TimeSpan IdempotencyRetention = BookingIdempotencyStore.Retention;

    /// <summary>Scope idempotency cho luồng tạo Hold.</summary>
    public const string IdempotencyScope = BookingIdempotencyStore.CreateHoldScope;

    public const int MaxActiveHoldsPerActorPerShow = 1;
    public const int MaxTicketsPerActorPerShow = 10;

    public async Task<CreateHoldResult> HandleAsync(
        CreateHoldRequest request, Guid actorId, CancellationToken ct)
    {
        // 1. Validate trùng Seat → reject. Thuần tuý từ request, không phụ thuộc trạng
        //    thái nào theo thời gian nên đặt trước idempotency.
        var seatIds = request.Seats.Select(s => s.InventoryUnitId).ToList();
        if (seatIds.Distinct().Count() != seatIds.Count)
            return CreateHoldResult.Fail(BookingErrorCode.DuplicateSeatInRequest, "Duplicate seat in request");

        // 2. Gộp trùng GaItem theo BucketId (ADR-003)
        var mergedGaItems = request.GaItems
            .GroupBy(g => g.BucketId)
            .Select(g => new GaHoldRequest(g.Key, g.Sum(x => x.Quantity)))
            .Where(g => g.Quantity > 0)
            .OrderBy(g => g.BucketId)
            .ToList();

        // Fingerprint do SERVER canonicalize (hop-dong-chung.md:22) và chỉ phụ thuộc
        // request, nên tính sẵn trước khi mở transaction. Nếu caller đã truyền
        // fingerprint thì dùng luôn — giữ tương thích với test cũ.
        var fingerprint = request.RequestFingerprint
            ?? BookingIdempotencyStore.ComputeFingerprint(
                IdempotencyScope,
                request.ShowId,
                seatIds,
                mergedGaItems.Select(g => new KeyValuePair<Guid, int>(g.BucketId, g.Quantity)));

        // 3. Transaction chung Inventory + Booking (ADR-006)
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(bookingDb);

        var holdId = Guid.NewGuid();
        DateTime expiresAt;
        ReserveSeatsResult? seatResult = null;

        try
        {
            // 4. Idempotency check (ADR-008) — TRƯỚC mọi điều kiện phụ thuộc thời gian.
            //    Lý do thứ tự này quan trọng: nếu attempt đầu đã tạo hold nhưng client
            //    mất response, retry cùng key PHẢI replay được hold đó. Nếu ta kiểm tra
            //    "show/ticket type còn bán không" trước, thì khi trạng thái bán đổi giữa
            //    hai lần gọi (show bị huỷ, hết cửa sổ bán) retry sẽ trả 409 và client
            //    không bao giờ biết inventory đã bị giữ.
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var check = await idempotency.AcquireAsync(
                    IdempotencyScope, actorId, request.IdempotencyKey, fingerprint, dbNow, ct);

                // replay / conflict / processing — không tạo Hold mới.
                // Đóng transaction rõ ràng thay vì trông cậy dispose (NEN_TANG-005).
                if (check.Decision == IdempotencyDecision.Replay)
                {
                    var replayedId = check.Record!.ResourceId!.Value;
                    // ExpiresAt phải là deadline thật của hold. Đọc trong transaction còn
                    // sống (bản ghi idempotency đã commit ở transaction trước nên READ
                    // COMMITTED thấy được) — dùng nhầm ExpiresAt của bản ghi idempotency
                    // sẽ trả mốc +24h retention thay vì +15 phút.
                    var replayedExpiresAt = await ReadHoldExpiresAtAsync(replayedId, actorId, ct);

                    await uow.RollbackAsync(ct);

                    if (replayedExpiresAt is null)
                    {
                        logger.LogError(
                            "Idempotent replay for hold {HoldId} has no readable hold; client must use a new key.",
                            replayedId);
                        return CreateHoldResult.Fail(BookingErrorCode.IdempotencyReplayUnavailable);
                    }

                    return CreateHoldResult.Replay(replayedId, replayedExpiresAt.Value, dbNow);
                }

                var decided = check.Decision switch
                {
                    IdempotencyDecision.Conflict => CreateHoldResult.Fail(
                        BookingErrorCode.IdempotencyKeyReused, "Idempotency key reused with different request"),
                    IdempotencyDecision.InProgress => CreateHoldResult.Fail(
                        BookingErrorCode.ConcurrentModification,
                        "Request with this idempotency key is still processing; retry shortly"),
                    _ => null
                };

                if (decided is not null)
                {
                    await uow.RollbackAsync(ct);
                    return decided;
                }
            }

            InventoryHoldMetrics.RecordRequest();

            if (seatIds.Count + mergedGaItems.Sum(x => x.Quantity) > MaxTicketsPerActorPerShow)
            {
                await uow.RollbackAsync(ct);
                return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange,
                    $"A maximum of {MaxTicketsPerActorPerShow} tickets may be held per show.");
            }

            var requestedTickets = seatIds.Count + mergedGaItems.Sum(x => x.Quantity);
            var usage = await ReadActorShowUsageAsync(actorId, request.ShowId, dbNow, ct);
            if (usage.ActiveHolds >= MaxActiveHoldsPerActorPerShow)
            {
                await uow.RollbackAsync(ct);
                return usage.HasPendingOrder
                    ? CreateHoldResult.Fail(BookingErrorCode.PendingOrderExists,
                        "A pending order already uses your hold for this show. Continue that checkout or wait for it to expire.",
                        existingOrderId: usage.PendingOrderId,
                        existingOrderHoldId: usage.PendingOrderHoldId)
                    : CreateHoldResult.Fail(BookingErrorCode.ActiveHoldExists,
                        "Cancel or finish the existing hold for this show before creating another.",
                        usage.ActiveHoldId);
            }
            if (usage.Tickets + requestedTickets > MaxTicketsPerActorPerShow)
            {
                await uow.RollbackAsync(ct);
                return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange,
                    $"A maximum of {MaxTicketsPerActorPerShow} tickets may be held per show.");
            }

            // 5. Từ đây là đường TẠO MỚI. Các điều kiện dưới đây đều phụ thuộc trạng
            //    thái bán hàng theo thời gian — cố ý chạy SAU idempotency (xem lý do ở bước 4).
            //    Mọi nhánh fail đều rollback để bản ghi Processing không bị commit.
            if (!await showAccessibility.IsSubscribableAsync(request.ShowId, ct))
            {
                await uow.RollbackAsync(ct);
                return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, "Show is no longer available");
            }

            // Map ghế → TicketTypeId (từ Inventory — cùng module), gom TicketTypeIds để validate
            var seatTicketTypeIds = await ResolveSeatTicketTypeIdsAsync(request.ShowId, seatIds, ct);
            if (seatTicketTypeIds is null)
            {
                await uow.RollbackAsync(ct);
                return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable, "Seat not found in inventory");
            }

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
                var now = dbNow;

                var ticketTypeQuantities = new Dictionary<Guid, int>();

                // Min/Max áp dụng cho tổng số vé của mỗi TicketType.
                foreach (var seatId in seatIds)
                {
                    var ttId = seatTicketTypeIds[seatId];
                    if (!ticketTypes.TryGetValue(ttId, out var tt) || !tt.IsSellableAt(now))
                    {
                        await uow.RollbackAsync(ct);
                        return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, $"TicketType {ttId} not active");
                    }
                    ticketTypeQuantities[ttId] = ticketTypeQuantities.GetValueOrDefault(ttId) + 1;
                }

                // Gộp GA theo TicketType để nhiều bucket cùng hạng được validate chung.
                foreach (var ga in mergedGaItems)
                {
                    if (!gaTicketTypeIds.TryGetValue(ga.BucketId, out var ttId)
                        || !ticketTypes.TryGetValue(ttId, out var tt)
                        || !tt.IsSellableAt(now))
                    {
                        await uow.RollbackAsync(ct);
                        return CreateHoldResult.Fail(BookingErrorCode.TicketTypeNotActive, $"TicketType {ttId} not active");
                    }

                    ticketTypeQuantities[ttId] = ticketTypeQuantities.GetValueOrDefault(ttId) + ga.Quantity;
                }

                foreach (var (ttId, quantity) in ticketTypeQuantities)
                {
                    var tt = ticketTypes[ttId];
                    var min = tt.MinPerOrder ?? 1;
                    var max = tt.MaxPerOrder ?? int.MaxValue;
                    if (quantity < min || quantity > max)
                    {
                        await uow.RollbackAsync(ct);
                        return CreateHoldResult.Fail(BookingErrorCode.OrderQuantityOutOfRange,
                            $"TicketType quantity {quantity} out of range [{min}, {max}]");
                    }
                }
            }

            expiresAt = dbNow.Add(DefaultHoldTtl);

            // 6. Giữ ghế — all-or-nothing
            if (seatIds.Count > 0)
            {
                seatResult = await inventory.TryHoldSeatsAsync(
                    request.ShowId, seatIds, holdId, expiresAt, dbNow, ct);
                if (!seatResult.Success)
                {
                    InventoryHoldMetrics.RecordUnavailable("seat");
                    await uow.RollbackAsync(ct);
                    return CreateHoldResult.Fail(BookingErrorCode.InventoryUnavailable,
                        $"Seat unavailable ({seatResult.ReservedCount}/{seatResult.RequestedCount} held)");
                }
            }

            // 7. Giữ GA capacity — all-or-nothing
            foreach (var ga in mergedGaItems)
            {
                var gaResult = await inventory.TryHoldGaCapacityAsync(
                    request.ShowId, ga.BucketId, ga.Quantity, holdId, expiresAt, dbNow, ct);
                if (!gaResult.Success)
                {
                    await uow.RollbackAsync(ct);
                    if (gaResult.Retryable)
                        return CreateHoldResult.Fail(BookingErrorCode.ConcurrentModification,
                            "Inventory is being released by another request. Retry with the same idempotency key.");

                    InventoryHoldMetrics.RecordUnavailable("ga");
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

            // D10a: lưu thứ tự khách chọn ghế. Đây là nguồn duy nhất để sau này gán ghế cho
            // từng vé — sắp xếp id không được phép vì id không mang ý nghĩa vị trí ghế.
            var selectionOrdinal = 0;
            foreach (var seatId in seatIds)
            {
                hold.Items.Add(new HoldItem
                {
                    Id = Guid.NewGuid(),
                    HoldId = holdId,
                    InventoryUnitId = seatId,
                    Quantity = 1,
                    SelectionOrdinal = ++selectionOrdinal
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
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                await idempotency.CompleteAsync(
                    IdempotencyScope, actorId, request.IdempotencyKey, holdId, 201, ct);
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

        return CreateHoldResult.Ok(holdId, expiresAt, dbNow);
    }

    private async Task<DateTime?> ReadHoldExpiresAtAsync(Guid holdId, Guid actorId, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        await using var cmd = new NpgsqlCommand(
            """SELECT "ExpiresAt" FROM "holds" WHERE "Id" = @id AND "ActorId" = @actorId""",
            conn, uow.Transaction);
        cmd.Parameters.AddWithValue("id", holdId);
        cmd.Parameters.AddWithValue("actorId", actorId);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is DateTime expiresAt ? DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc) : null;
    }

    private async Task<(int ActiveHolds, long Tickets, bool HasPendingOrder, Guid? ActiveHoldId, Guid? PendingOrderId, Guid? PendingOrderHoldId)> ReadActorShowUsageAsync(
        Guid actorId, Guid showId, DateTime dbNow, CancellationToken ct)
    {
        var connection = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var transaction = uow.Transaction;
        var lockKey = $"booking-hold:{actorId:N}:{showId:N}";

        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue("key", lockKey);
            await lockCommand.ExecuteScalarAsync(ct);
        }

        await using var command = new NpgsqlCommand(
            """
             SELECT COUNT(DISTINCT h."Id") FILTER (
                        WHERE h."Status" = 'Active' AND h."ExpiresAt" > @dbNow)::int AS active_holds,
                   COALESCE(SUM(hi."Quantity") FILTER (
                       WHERE (h."Status" = 'Active' AND h."ExpiresAt" > @dbNow)
                          OR (o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow)
                          OR o."Status" = 'Paid'), 0)::bigint AS tickets,
                   COALESCE(BOOL_OR(o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow), FALSE)
                       AS has_pending_order,
                   (ARRAY_AGG(h."Id" ORDER BY h."CreatedAt" DESC, h."Id" DESC)
                       FILTER (WHERE h."Status" = 'Active' AND h."ExpiresAt" > @dbNow))[1] AS active_hold_id,
                   (ARRAY_AGG(o."Id" ORDER BY o."CreatedAt" DESC, o."Id" DESC)
                       FILTER (WHERE o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow))[1] AS pending_order_id,
                   (ARRAY_AGG(h."Id" ORDER BY o."CreatedAt" DESC, o."Id" DESC)
                       FILTER (WHERE o."Status" = 'PendingPayment' AND o."ExpiresAt" > @dbNow))[1] AS pending_order_hold_id
            FROM "holds" h
            JOIN "hold_items" hi ON hi."HoldId" = h."Id"
            LEFT JOIN "orders" o ON o."HoldId" = h."Id"
            WHERE h."ActorId" = @actorId AND h."ShowId" = @showId
            """,
            connection, transaction);
        command.Parameters.AddWithValue("actorId", actorId);
        command.Parameters.AddWithValue("showId", showId);
        command.Parameters.AddWithValue("dbNow", dbNow);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return (0, 0, false, null, null, null);
        return (
            reader.GetInt32(0),
            reader.GetInt64(1),
            reader.GetBoolean(2),
            reader.IsDBNull(3) ? null : reader.GetGuid(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4),
            reader.IsDBNull(5) ? null : reader.GetGuid(5));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>Map InventoryUnitId → TicketTypeId. Trả null nếu có ghế không thuộc show.</summary>
    private async Task<Dictionary<Guid, Guid>?> ResolveSeatTicketTypeIdsAsync(
        Guid showId, IReadOnlyList<Guid> seatIds, CancellationToken ct)
    {
        if (seatIds.Count == 0) return new Dictionary<Guid, Guid>();

        var rows = await inventoryMetadata.GetSeatsAsync(seatIds, ct);
        if (rows.Count != seatIds.Distinct().Count() || rows.Values.Any(row => row.ShowId != showId))
            return null; // có ghế không thuộc show

        return rows.ToDictionary(row => row.Key, row => row.Value.TicketTypeId);
    }

    /// <summary>Map BucketId → TicketTypeId (từ Inventory). Trả rỗng nếu không có GA items.</summary>
    private async Task<Dictionary<Guid, Guid>> ResolveGaTicketTypeIdsAsync(
        Guid showId, IReadOnlyList<GaHoldRequest> gaItems, CancellationToken ct)
    {
        if (gaItems.Count == 0) return new Dictionary<Guid, Guid>();

        var bucketIds = gaItems.Select(g => g.BucketId).ToArray();
        var rows = await inventoryMetadata.GetBucketTicketTypeIdsAsync(showId, bucketIds, ct);
        return rows.ToDictionary(row => row.Key, row => row.Value);
    }
}
