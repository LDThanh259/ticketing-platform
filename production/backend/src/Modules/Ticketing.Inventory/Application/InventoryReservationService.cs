using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Giữ chỗ kho hàng theo pattern spike booking-concurrency, dịch sang EF Core.
///
/// Concurrency model:
/// - Reserved seat: conditional UPDATE một câu (chỉ giữ ghế Available hoặc Held-hết-hạn),
///   lock row bằng UPDATE — đúng pattern spike (all-or-nothing, không cần SELECT FOR UPDATE riêng).
/// - GA: UPDATE bucket giữ capacity trong WHERE — CHECK constraint backstop ở DB.
///
/// Transaction do caller (ICrossModuleUnitOfWork / HoldExpiryWorker) điều phối —
/// service này KHÔNG tự commit/rollback. Mỗi thao tác ghi thành công gọi
/// <see cref="IAvailabilityNotifier.NotifyAsync"/> trước khi return (Phase 5 realtime).
/// </summary>
public sealed class InventoryReservationService : IInventoryReservationService
{
    private readonly InventoryDbContext _db;
    private readonly IAvailabilityNotifier _notifier;
    private readonly ICrossModuleUnitOfWork? _uow;

    public InventoryReservationService(
        InventoryDbContext db, IAvailabilityNotifier notifier, ICrossModuleUnitOfWork? uow = null)
    {
        _db = db;
        _notifier = notifier;
        _uow = uow;
    }

    public async Task<ReserveSeatsResult> TryHoldSeatsAsync(
        Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct)
    {
        // Sort deterministic lock order (ADR-004) — 2 request chọn ghế theo thứ tự ngược nhau
        // vẫn lock cùng thứ tự → không deadlock 40P01 dưới tải cao.
        var ids = inventoryUnitIds.Distinct().OrderBy(id => id).ToArray();
        if (ids.Length == 0)
            return new ReserveSeatsResult(false, 0, 0);

        var (connection, transaction) = GetUnitOfWorkTransaction();

        // All-or-nothing: chỉ giữ ghế Available hoặc Held đã hết hạn.
        // KHÔNG dùng NOT EXISTS subquery — dưới READ COMMITTED, EvalPlanQual re-check
        // của UPDATE không re-run subquery với tuple mới khi row bị sửa bởi transaction
        // khác → 2 transactions cùng pass → over-booking (bán 2 vé cho 1 ghế).
        // WHERE trực tiếp trên row → EPQ re-check hoạt động đúng → contender thứ 2 thấy
        // 'Held' (chưa hết hạn) → 0 rows → all-or-nothing đúng.
        //
        // Chạy TRỰC TIẾP trên connection/transaction của UoW (pattern giống idempotency
        // trong CreateHoldHandler) — KHÔNG qua EF context enlist. SetDbConnection +
        // UseTransaction làm hỏng row-lock serialization dưới tải concurrent (over-booking).
        //
        // Lấy Version MỚI qua RETURNING ngay trong UPDATE — không cần query lại sau UPDATE
        // trong cùng transaction (query thứ 2 cũng phá serialization).
        var versions = new Dictionary<Guid, long>();
        var totalUpdated = 0;

        foreach (var id in ids)
        {
            await using var cmd = connection.CreateCommand();
            if (transaction is not null)
                cmd.Transaction = transaction;
            cmd.CommandText = """
                UPDATE "inventory_units"
                SET "Status" = 'Held',
                    "ActiveHoldId" = @holdId,
                    "HoldExpiresAt" = @expiresAt,
                    "Version" = "Version" + 1
                WHERE "ShowId" = @showId
                  AND "Id" = @id
                  AND (
                      "Status" = 'Available'
                      OR ("Status" = 'Held' AND "HoldExpiresAt" IS NOT NULL AND "HoldExpiresAt" <= @dbNow)
                  )
                RETURNING "Id", "Version"
                """;
            cmd.Parameters.Add(new NpgsqlParameter("holdId", holdId));
            cmd.Parameters.Add(new NpgsqlParameter("expiresAt", expiresAt));
            cmd.Parameters.Add(new NpgsqlParameter("showId", showId));
            cmd.Parameters.Add(new NpgsqlParameter("id", id));
            cmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));

            // No manual Open: Npgsql opens the connection per command and closes it when the
            // command is disposed. A UoW/transaction keeps it open for its own duration.
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    versions[reader.GetGuid(0)] = reader.GetInt64(1);
                    totalUpdated++;
                }
            }
        }

        var success = totalUpdated == ids.Length;
        // KHÔNG gọi NotifySeatChangesAsync trong transaction — bất kỳ await nào sau UPDATE
        // trước commit đều phá row-lock serialization dưới tải concurrent (over-booking).
        // Caller gọi notify SAU commit, dùng Versions trả về từ đây.

        return new ReserveSeatsResult(success, ids.Length, totalUpdated, success ? versions : null);
    }

    public async Task<ReserveGaResult> TryHoldGaCapacityAsync(
        Guid showId, Guid bucketId, int quantity, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct)
    {
        if (quantity <= 0)
            return new ReserveGaResult(false, 0);

        var (connection, transaction) = GetUnitOfWorkTransaction();

        // Cùng pattern: raw command trên connection/transaction của UoW.
        // Atomic reclaim + reserve: the counter excludes expired GA holds only when
        // this transaction can also claim their rows, then pairs that reclaim with
        // the new reservation. A failed capacity check leaves the expired rows intact.
        await using var cmd = connection.CreateCommand();
        if (transaction is not null)
            cmd.Transaction = transaction;
        cmd.CommandText = """
            WITH expired AS MATERIALIZED (
                SELECT "Id", "Quantity"
                FROM "inventory_bucket_holds"
                WHERE "BucketId" = @bucketId
                  AND "Released" = FALSE
                  AND "ExpiresAt" <= @dbNow
                ORDER BY "BucketId", "Id"
                FOR UPDATE SKIP LOCKED
            ), expired_total AS (
                SELECT COALESCE(SUM("Quantity"), 0)::int AS quantity FROM expired
            ), updated AS (
                UPDATE "inventory_buckets" b
                SET "HeldQuantity" = b."HeldQuantity" - expired_total.quantity + @qty,
                    "Version" = b."Version" + 1
                FROM expired_total
                WHERE b."Id" = @bucketId
                  AND b."ShowId" = @showId
                  AND b."SellableCapacity" - b."SoldQuantity" - (b."HeldQuantity" - expired_total.quantity) >= @qty
                RETURNING b."Id", b."Version",
                          b."SellableCapacity" - b."SoldQuantity" - b."HeldQuantity" AS remaining
            ), released AS (
                UPDATE "inventory_bucket_holds" h
                SET "Released" = TRUE
                FROM expired e, updated u
                WHERE h."Id" = e."Id"
                RETURNING h."Id"
            ), inserted AS (
                INSERT INTO "inventory_bucket_holds"
                    ("HoldId", "BucketId", "Quantity", "ExpiresAt", "Released", "CreatedAt")
                SELECT @holdId, u."Id", @qty, @expiresAt, FALSE, now()
                FROM updated u
                RETURNING 1
            )
            SELECT u."remaining", u."Version" FROM updated u;
            """;
        cmd.Parameters.Add(new NpgsqlParameter("qty", quantity));
        cmd.Parameters.Add(new NpgsqlParameter("bucketId", bucketId));
        cmd.Parameters.Add(new NpgsqlParameter("showId", showId));
        cmd.Parameters.Add(new NpgsqlParameter("holdId", holdId));
        cmd.Parameters.Add(new NpgsqlParameter("expiresAt", expiresAt));
        cmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));

        var remaining = 0;
        long version = 0;
        var updated = 0;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                updated++;
                remaining = reader.GetInt32(0);
                version = reader.GetInt64(1);
            }
        }

        if (updated > 0)
        {
            await NotifyBucketChangeAsync(showId, bucketId, remaining, version, ct);
            return new ReserveGaResult(true, remaining);
        }

        // Capacity hết — trả số Available thật cho caller (để hiển thị).
        // Đọc TRÊN CÙNG connection UoW (không mở connection pool mới qua _db context —
        // dưới tải cao 300 contenders giữ pool connections → pool exhaustion → timeout).
        var current = 0;
        var expiredRowsRemain = false;
        await using (var availCmd = connection.CreateCommand())
        {
            if (transaction is not null)
                availCmd.Transaction = transaction;
            availCmd.CommandText = """
                SELECT b."SellableCapacity" - b."SoldQuantity" - b."HeldQuantity"
                       + COALESCE((
                           SELECT SUM(h."Quantity")
                           FROM "inventory_bucket_holds" h
                           WHERE h."BucketId" = b."Id"
                             AND h."Released" = FALSE
                             AND h."ExpiresAt" <= @dbNow
                       ), 0),
                       EXISTS (
                           SELECT 1 FROM "inventory_bucket_holds" h
                           WHERE h."BucketId" = b."Id"
                             AND h."Released" = FALSE
                             AND h."ExpiresAt" <= @dbNow
                       )
                FROM "inventory_buckets" b
                WHERE b."Id" = @bucketId AND b."ShowId" = @showId
                """;
            availCmd.Parameters.Add(new NpgsqlParameter("bucketId", bucketId));
            availCmd.Parameters.Add(new NpgsqlParameter("showId", showId));
            availCmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));
            await using var reader = await availCmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                current = Convert.ToInt32(reader.GetValue(0));
                expiredRowsRemain = reader.GetBoolean(1);
            }
        }
        return new ReserveGaResult(false, current, Retryable: expiredRowsRemain && current >= quantity);
    }

    public async Task ReleaseHoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct)
    {
        var (connection, transaction) = GetUnitOfWorkTransaction();

        var seatIds = await _db.InventoryUnits
            .Where(u => u.ActiveHoldId == holdId && u.Status == InventoryUnitStatus.Held)
            .Select(u => u.Id)
            .ToListAsync(ct);
        seatIds.Sort();

        if (seatIds.Count > 0)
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
                connection, transaction);
            seatCmd.Parameters.Add(new NpgsqlParameter<Guid[]>("ids", seatIds.ToArray()));
            seatCmd.Parameters.AddWithValue("holdId", holdId);
            await seatCmd.ExecuteNonQueryAsync(ct);
        }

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
            connection, transaction);
        gaCmd.Parameters.AddWithValue("holdId", holdId);
        gaCmd.Parameters.AddWithValue("dbNow", dbNow);
        await gaCmd.ExecuteNonQueryAsync(ct);
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction? Transaction) GetUnitOfWorkTransaction()
    {
        var uow = _uow ?? throw new InvalidOperationException("A unit of work is required for hold operations.");
        if (_db.Database.CurrentTransaction is null)
            uow.Enlist(_db);

        return (uow.Connection ?? throw new InvalidOperationException("UoW connection not started."), uow.Transaction);
    }

    private void EnlistForActiveUnitOfWork()
    {
        if (_uow?.Transaction is not null && _db.Database.CurrentTransaction is null)
            _uow.Enlist(_db);
    }

    public async Task MarkSoldAsync(
        Guid holdId, DateTime dbNow,
        IReadOnlyCollection<Guid> inventoryUnitIds,
        IReadOnlyDictionary<Guid, int> bucketQuantities,
        CancellationToken ct)
    {
        EnlistForActiveUnitOfWork();
        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        var expectedUnitIds = inventoryUnitIds.Distinct().OrderBy(id => id).ToArray();
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        // Lock the expected rows before reading them. A missing/expired unit is
        // a hard failure, never a partial sale.
        await using (var lockCmd = connection.CreateCommand())
        {
            lockCmd.Transaction = (NpgsqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
            lockCmd.CommandText = "SELECT \"Id\" FROM \"inventory_units\" WHERE \"Id\" = ANY(@ids) ORDER BY \"Id\" FOR UPDATE";
            lockCmd.Parameters.Add(new NpgsqlParameter<Guid[]>("ids", expectedUnitIds));
            await using var locked = await lockCmd.ExecuteReaderAsync(ct);
            var lockedIds = new HashSet<Guid>();
            while (await locked.ReadAsync(ct)) lockedIds.Add(locked.GetGuid(0));
            if (lockedIds.Count != expectedUnitIds.Length)
                throw new InvalidOperationException($"Hold {holdId} references missing inventory units.");
        }

        var units = await _db.InventoryUnits
            .Where(u => expectedUnitIds.Contains(u.Id)
                && u.ActiveHoldId == holdId
                && u.Status == InventoryUnitStatus.Held
                && u.HoldExpiresAt != null
                && u.HoldExpiresAt > dbNow)
            .OrderBy(u => u.Id)
            .ToListAsync(ct);

        if (units.Count != expectedUnitIds.Length)
            throw new InvalidOperationException($"Hold {holdId} no longer owns all requested inventory units.");

        foreach (var unit in units)
        {
            unit.Status = InventoryUnitStatus.Sold;
            unit.SoldAt = dbNow;
            unit.ActiveHoldId = null;
            unit.HoldExpiresAt = null;
            unit.Version++;
        }

        var bucketResults = new List<(Guid BucketId, Guid ShowId, int Remaining, long Version)>();
        var activeBucketQuantities = new Dictionary<Guid, int>();
        await using (var lockCmd = connection.CreateCommand())
        {
            lockCmd.Transaction = (NpgsqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
            lockCmd.CommandText = """
                SELECT "BucketId", "Quantity", "ExpiresAt"
                FROM "inventory_bucket_holds"
                WHERE "HoldId" = @holdId AND "Released" = FALSE
                ORDER BY "BucketId", "Id"
                FOR UPDATE
                """;
            lockCmd.Parameters.Add(new NpgsqlParameter("holdId", holdId));
            await using var reader = await lockCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.GetFieldValue<DateTime>(2) <= dbNow)
                    throw new InvalidOperationException($"Hold {holdId} has expired inventory allocation.");
                var bucketId = reader.GetGuid(0);
                activeBucketQuantities[bucketId] = activeBucketQuantities.GetValueOrDefault(bucketId) + reader.GetInt32(1);
            }
        }

        if (activeBucketQuantities.Count != bucketQuantities.Count
            || activeBucketQuantities.Any(x => !bucketQuantities.TryGetValue(x.Key, out var qty) || qty != x.Value))
            throw new InvalidOperationException($"Hold {holdId} no longer owns all requested GA inventory.");

        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = (NpgsqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = """
                WITH sold AS (
                    UPDATE "inventory_bucket_holds"
                    SET "Released" = TRUE,
                        "SoldAt" = @dbNow
                    WHERE "Id" IN (
                        SELECT h."Id"
                        FROM "inventory_bucket_holds" h
                        JOIN "inventory_buckets" b ON b."Id" = h."BucketId"
                        WHERE h."HoldId" = @holdId
                          AND h."Released" = FALSE
                          AND h."ExpiresAt" > @dbNow
                        ORDER BY b."Id", h."Id"
                        FOR UPDATE OF h, b
                    )
                    RETURNING "BucketId", "Quantity"
                ), agg AS (
                    SELECT "BucketId", SUM("Quantity")::int AS qty
                    FROM sold
                    GROUP BY "BucketId"
                ), locked_buckets AS MATERIALIZED (
                    SELECT b."Id"
                    FROM "inventory_buckets" b
                    JOIN agg a ON a."BucketId" = b."Id"
                    ORDER BY b."Id"
                    FOR UPDATE OF b
                ), moved AS (
                    UPDATE "inventory_buckets" b
                    SET "HeldQuantity" = b."HeldQuantity" - agg.qty,
                        "SoldQuantity" = b."SoldQuantity" + agg.qty,
                        "Version" = b."Version" + 1
                    FROM agg
                    JOIN locked_buckets l ON l."Id" = agg."BucketId"
                    WHERE b."Id" = agg."BucketId"
                      AND b."HeldQuantity" >= agg.qty
                    RETURNING b."Id", b."ShowId", b."Version",
                              b."SellableCapacity" - b."SoldQuantity" - b."HeldQuantity" AS remaining
                )
                SELECT "Id", "ShowId", "remaining", "Version" FROM moved
                """;
            cmd.Parameters.Add(new NpgsqlParameter("holdId", holdId));
            cmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                bucketResults.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2), reader.GetInt64(3)));
            }
        }

        if (bucketResults.Count != activeBucketQuantities.Count)
            throw new InvalidOperationException($"Hold {holdId} could not move all GA inventory to sold.");

        await _db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);

        if (units.Count > 0)
        {
            var versions = units.ToDictionary(u => u.Id, u => (long)u.Version);
            await NotifySeatChangesAsync(units.Select(u => u.Id).ToArray(),
                units[0].ShowId, InventoryUnitStatus.Sold, null, versions, ct);
        }

        foreach (var bucket in bucketResults)
            await NotifyBucketChangeAsync(bucket.ShowId, bucket.BucketId, bucket.Remaining, bucket.Version, ct);
    }

    /// <inheritdoc />
    public async Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)
    {
        // F1-GA fix — sweep 2 pha trong MỘT statement (CTE):
        //   1. released: claim + đánh dấu Released=TRUE các row hết hạn
        //      (FOR UPDATE SKIP LOCKED -> nhiều replica không double-release).
        //   2. decremented: decrement HeldQuantity GỘP THEO bucket (SUM trước khi UPDATE) —
        //      tránh chuỗi UPDATE liên tiếp trên cùng bucket trong 1 batch gây lock contention.
        // Notify SAU khi statement tự commit, gộp theo ShowId (join từ inventory_buckets),
        // AvailableCount = remaining sau decrement — đúng nguyên tắc seat sweep.
        // Yêu cầu relational provider (raw SQL) — chỉ chạy trên Postgres.
        if (batchSize <= 0) return 0;

        // Không có UoW/transaction ở đường worker nên connection từ DbContext đang đóng.
        // Npgsql >= 6 KHÔNG tự mở connection khi execute -> phải mở ở đây, và tự đóng
        // lại khi xong (kể cả khi throw) thay vì giữ tới lúc scope dispose.
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync(ct);
        try
        {
            var results = new List<(Guid BucketId, Guid ShowId, int Remaining, long Version)>();
            var releasedRows = 0L;
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    WITH released AS (
                        UPDATE "inventory_bucket_holds"
                        SET "Released" = TRUE
                        WHERE "Id" IN (
                            SELECT s."Id"
                            FROM "inventory_bucket_holds" AS s
                            WHERE s."Released" = FALSE
                              AND s."ExpiresAt" <= @dbNow
                            ORDER BY s."BucketId", s."Id"
                            LIMIT @batchSize
                            FOR UPDATE SKIP LOCKED
                        )
                        RETURNING "BucketId", "Quantity"
                    ), agg AS (
                        SELECT r."BucketId", SUM(r."Quantity") AS total_qty
                        FROM released r
                        GROUP BY r."BucketId"
                    ), locked_buckets AS MATERIALIZED (
                        SELECT b."Id"
                        FROM "inventory_buckets" b
                        JOIN agg a ON a."BucketId" = b."Id"
                        ORDER BY b."Id"
                        FOR UPDATE OF b
                    ), decremented AS (
                        UPDATE "inventory_buckets" AS b
                        SET "HeldQuantity" = b."HeldQuantity" - agg.total_qty,
                            "Version" = b."Version" + 1
                        FROM agg
                        JOIN locked_buckets l ON l."Id" = agg."BucketId"
                        WHERE b."Id" = agg."BucketId"
                        -- RETURNING cua data-modifying statement dung ten cot tran (Postgres).
                        RETURNING b."ShowId", b."Id", b."Version",
                                  b."SellableCapacity" - b."SoldQuantity" - b."HeldQuantity" AS remaining
                    )
                    SELECT (SELECT COUNT(*) FROM released) AS released_rows,
                           d."ShowId", d."Id", d."remaining", d."Version"
                    FROM decremented d;
                    """;
                cmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));
                cmd.Parameters.Add(new NpgsqlParameter("batchSize", batchSize));

                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    releasedRows = reader.GetInt64(0);
                    results.Add((reader.GetGuid(2), reader.GetGuid(1), reader.GetInt32(3), reader.GetInt64(4)));
                }
            }

            if (results.Count == 0) return 0;

            foreach (var group in results.GroupBy(r => r.ShowId))
            {
                foreach (var item in group)
                {
                    await NotifyBucketChangeAsync(group.Key, item.BucketId, item.Remaining, item.Version, ct);
                }
            }

            // Trả số HOLD ROW đã release (đúng doc interface) — không phải số bucket decrement
            return (int)releasedRows;
        }
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }

    public async Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)
    {
        // F3 fix — SINGLE-STATEMENT conditional UPDATE (pattern TryHoldSeatsAsync):
        //   - WHERE re-check "Held + hết hạn" ngay trên row trong cùng statement ->
        //     không còn khoảng hở SELECT->UPDATE để hold mới chiếm ghế giữa chừng
        //     (trước đây SELECT ids rồi ExecuteUpdate theo Ids là 2 bước non-atomic).
        //   - FOR UPDATE SKIP LOCKED trong subquery -> nhiều worker replica chạy song
        //     song không double-release (pattern giống OutboxRepository.ClaimPendingAsync).
        //   - RETURNING Id/ShowId/Version -> notify gộp đúng theo ShowId sau khi UPDATE
        //     tự commit (không còn bug FirstOrDefault() lấy ShowId dòng đầu cho cả batch).
        // Lưu ý: method này yêu cầu relational provider (raw SQL) — chỉ chạy trên Postgres.
        if (batchSize <= 0) return 0;

        // Xem ReleaseExpiredGaBatchAsync: mở ở đây, đóng lại trong finally.
        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync(ct);
        try
        {
            var released = new List<(Guid Id, Guid ShowId, long Version)>();
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                    UPDATE "inventory_units" AS u
                    SET "Status" = 'Available',
                        "ActiveHoldId" = NULL,
                        "HoldExpiresAt" = NULL,
                        "Version" = u."Version" + 1
                    WHERE u."Id" IN (
                        SELECT s."Id"
                        FROM "inventory_units" AS s
                        WHERE s."Status" = 'Held'
                          AND s."HoldExpiresAt" IS NOT NULL
                          AND s."HoldExpiresAt" <= @dbNow
                        ORDER BY s."Id"
                        LIMIT @batchSize
                        FOR UPDATE SKIP LOCKED
                    )
                    RETURNING u."Id", u."ShowId", u."Version"
                    """;
                cmd.Parameters.Add(new NpgsqlParameter("dbNow", dbNow));
                cmd.Parameters.Add(new NpgsqlParameter("batchSize", batchSize));

                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    released.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetInt64(2)));
                }
            }

            if (released.Count == 0) return 0;

            // Notify SAU khi UPDATE đã commit (autocommit) — gộp theo ShowId để listener
            // trên mỗi show nhận đúng event của show mình.
            foreach (var group in released.GroupBy(r => r.ShowId))
            {
                var versions = group.ToDictionary(g => g.Id, g => g.Version);
                await NotifySeatChangesAsync(
                    group.Select(g => g.Id).ToList(),
                    group.Key,
                    InventoryUnitStatus.Available,
                    null,
                    versions,
                    ct);
            }

            return released.Count;
        }
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }

    public async Task NotifySeatHoldAsync(
        Guid showId, IReadOnlyDictionary<Guid, long> versions, DateTime expiresAt, CancellationToken ct)
    {
        if (versions.Count == 0) return;

        // Gọi SAU commit (handler gọi sau CommitAsync) — KHÔNG trong transaction.
        var changes = versions.Select(kv => new AvailabilityChangedPayload(
            showId,
            "Seat",
            kv.Key,
            InventoryUnitStatus.Held.ToString(),
            null,
            kv.Value)).ToList();

        await _notifier.NotifyAsync(changes, ct);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async Task NotifySeatChangesAsync(
        IReadOnlyCollection<Guid> unitIds, Guid showId, InventoryUnitStatus newStatus, DateTime? expiresAt,
        IReadOnlyDictionary<Guid, long> versions, CancellationToken ct)
    {
        if (unitIds.Count == 0) return;

        // Version lấy từ RETURNING của UPDATE (tăng sau mỗi hold) — dùng cho FE dedupe.
        // KHÔNG query lại DB sau UPDATE (query thứ 2 trong transaction phá row-lock serialization).
        var changes = unitIds.Select(id => new AvailabilityChangedPayload(
            showId,
            "Seat",
            id,
            newStatus.ToString(),
            null,
            versions.TryGetValue(id, out var v) ? v : 0)).ToList();

        await _notifier.NotifyAsync(changes, ct);
    }

    private async Task NotifyBucketChangeAsync(Guid showId, Guid bucketId, int available, long version, CancellationToken ct)
    {
        var change = new AvailabilityChangedPayload(
            showId,
            "Bucket",
            bucketId,
            "Held",
            available,
            version);

        await _notifier.NotifyAsync([change], ct);
    }
}
