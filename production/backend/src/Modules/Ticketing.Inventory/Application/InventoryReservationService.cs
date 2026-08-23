using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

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

    public InventoryReservationService(InventoryDbContext db, IAvailabilityNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task<ReserveSeatsResult> TryHoldSeatsAsync(
        Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId,
        DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken ct)
    {
        // Sort deterministic lock order (ADR-004) — 2 request chọn ghế theo thứ tự ngược nhau
        // vẫn lock cùng thứ tự → không deadlock 40P01 dưới tải cao.
        var ids = inventoryUnitIds.Distinct().OrderBy(id => id).ToArray();
        if (ids.Length == 0)
            return new ReserveSeatsResult(false, 0, 0);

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

            if (connection.State != System.Data.ConnectionState.Open)
                await connection.OpenAsync(ct);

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
        DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken ct)
    {
        if (quantity <= 0)
            return new ReserveGaResult(false, 0);

        // Cùng pattern: raw command trên connection/transaction của UoW.
        // UPDATE có điều kiện capacity trong WHERE — CHECK constraint chk_bucket_capacity backstop.
        await using var cmd = connection.CreateCommand();
        if (transaction is not null)
            cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE "inventory_buckets"
            SET "HeldQuantity" = "HeldQuantity" + @quantity
            WHERE "Id" = @bucketId
              AND "ShowId" = @showId
              AND "SoldQuantity" + "HeldQuantity" + @quantity <= "SellableCapacity"
            RETURNING "SellableCapacity" - "SoldQuantity" - "HeldQuantity"
            """;
        cmd.Parameters.Add(new NpgsqlParameter("quantity", quantity));
        cmd.Parameters.Add(new NpgsqlParameter("bucketId", bucketId));
        cmd.Parameters.Add(new NpgsqlParameter("showId", showId));

        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);

        var remaining = 0;
        var updated = 0;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                updated++;
                remaining = reader.GetInt32(0);
            }
        }

        if (updated > 0)
        {
            await NotifyBucketChangeAsync(showId, bucketId, remaining, ct);
            return new ReserveGaResult(true, remaining);
        }

        // Capacity hết — trả số Available thật cho caller (để hiển thị).
        // Đọc TRÊN CÙNG connection UoW (không mở connection pool mới qua _db context —
        // dưới tải cao 300 contenders giữ pool connections → pool exhaustion → timeout).
        var current = 0;
        await using (var availCmd = connection.CreateCommand())
        {
            if (transaction is not null)
                availCmd.Transaction = transaction;
            availCmd.CommandText = """
                SELECT "SellableCapacity" - "SoldQuantity" - "HeldQuantity"
                FROM "inventory_buckets"
                WHERE "Id" = @bucketId AND "ShowId" = @showId
                """;
            availCmd.Parameters.Add(new NpgsqlParameter("bucketId", bucketId));
            availCmd.Parameters.Add(new NpgsqlParameter("showId", showId));
            var result = await availCmd.ExecuteScalarAsync(ct);
            if (result is not null)
                current = Convert.ToInt32(result);
        }
        return new ReserveGaResult(false, current);
    }

    public async Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct)
    {
        var units = await _db.InventoryUnits
            .Where(u => u.ActiveHoldId == holdId && u.Status == InventoryUnitStatus.Held)
            .ToListAsync(ct);

        if (units.Count == 0) return;

        foreach (var unit in units)
        {
            unit.Status = InventoryUnitStatus.Sold;
            unit.SoldAt = dbNow;
            unit.ActiveHoldId = null;
            unit.HoldExpiresAt = null;
            unit.Version++;
        }
        await _db.SaveChangesAsync(ct);

        // Units là tracked entities — Version mới đã có sẵn (unit.Version++ ở trên).
        var versions = units.ToDictionary(u => u.Id, u => (long)u.Version);
        await NotifySeatChangesAsync(units.Select(u => u.Id).ToArray(),
            units[0].ShowId, InventoryUnitStatus.Sold, null, versions, ct);
    }

    public async Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)
    {
        var expiredIds = await _db.InventoryUnits
            .Where(u => u.Status == InventoryUnitStatus.Held
                && u.HoldExpiresAt != null && u.HoldExpiresAt <= dbNow)
            .OrderBy(u => u.HoldExpiresAt)
            .Take(batchSize)
            .Select(u => u.Id)
            .ToListAsync(ct);

        if (expiredIds.Count == 0) return 0;

        // Lấy ShowId trước khi update (để notify)
        var showIds = await _db.InventoryUnits
            .Where(u => expiredIds.Contains(u.Id))
            .Select(u => new { u.Id, u.ShowId })
            .ToListAsync(ct);

        var updated = await _db.InventoryUnits
            .Where(u => expiredIds.Contains(u.Id))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.Status, InventoryUnitStatus.Available)
                .SetProperty(u => u.ActiveHoldId, (Guid?)null)
                .SetProperty(u => u.HoldExpiresAt, (DateTime?)null)
                .SetProperty(u => u.Version, u => u.Version + 1),
                ct);

        // Version mới của các row vừa release (ExecuteUpdateAsync không track) —
        // query lại để payload notify có Version đúng cho FE dedupe.
        var releasedVersions = await _db.InventoryUnits
            .AsNoTracking()
            .Where(u => expiredIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Version })
            .ToDictionaryAsync(x => x.Id, x => (long)x.Version, ct);

        await NotifySeatChangesAsync(expiredIds, showIds.FirstOrDefault()?.ShowId ?? Guid.Empty,
            InventoryUnitStatus.Available, null, releasedVersions, ct);

        return updated;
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

    private async Task NotifyBucketChangeAsync(Guid showId, Guid bucketId, int available, CancellationToken ct)
    {
        var change = new AvailabilityChangedPayload(
            showId,
            "Bucket",
            bucketId,
            "Held",
            available,
            DateTime.UtcNow.Ticks);

        await _notifier.NotifyAsync([change], ct);
    }
}
