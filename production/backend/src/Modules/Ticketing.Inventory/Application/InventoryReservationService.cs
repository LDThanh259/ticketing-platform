using Microsoft.EntityFrameworkCore;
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
        DateTime expiresAt, DateTime dbNow, CancellationToken ct)
    {
        // Sort deterministic lock order (ADR-004) — 2 request chọn ghế theo thứ tự ngược nhau
        // vẫn lock cùng thứ tự → không deadlock 40P01 dưới tải cao.
        var ids = inventoryUnitIds.Distinct().OrderBy(id => id).ToArray();
        if (ids.Length == 0)
            return new ReserveSeatsResult(false, 0, 0);

        // All-or-nothing trong MỘT statement: chỉ UPDATE khi KHÔNG tồn tại ghế nào
        // trong danh sách không đủ điều kiện (Available hoặc Held-hết-hạn).
        // Nếu 1 ghế bị giữ/sold → 0 rows affected → không giữ ghế nào cả.
        var updated = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "inventory_units"
            SET "Status" = 'Held',
                "ActiveHoldId" = {holdId},
                "HoldExpiresAt" = {expiresAt},
                "Version" = "Version" + 1
            WHERE "ShowId" = {showId}
              AND "Id" = ANY({ids})
              AND NOT EXISTS (
                  SELECT 1 FROM "inventory_units" u2
                  WHERE u2."ShowId" = {showId}
                    AND u2."Id" = ANY({ids})
                    AND NOT (
                        u2."Status" = 'Available'
                        OR (u2."Status" = 'Held' AND u2."HoldExpiresAt" IS NOT NULL AND u2."HoldExpiresAt" <= {dbNow})
                    )
              )
            """,
            ct);

        var success = updated == ids.Length;
        if (success)
        {
            await NotifySeatChangesAsync(ids, showId, InventoryUnitStatus.Held, expiresAt, ct);
        }

        return new ReserveSeatsResult(success, ids.Length, updated);
    }

    public async Task<ReserveGaResult> TryHoldGaCapacityAsync(
        Guid showId, Guid bucketId, int quantity, Guid holdId,
        DateTime expiresAt, DateTime dbNow, CancellationToken ct)
    {
        if (quantity <= 0)
            return new ReserveGaResult(false, 0);

        var updated = await _db.InventoryBuckets
            .Where(b => b.Id == bucketId && b.ShowId == showId
                && b.SoldQuantity + b.HeldQuantity + quantity <= b.SellableCapacity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.HeldQuantity, b => b.HeldQuantity + quantity),
                ct);

        if (updated > 0)
        {
            var available = await GetBucketAvailableAsync(bucketId, ct);
            await NotifyBucketChangeAsync(showId, bucketId, available, ct);
            return new ReserveGaResult(true, available);
        }

        // Capacity hết — trả số Available thật cho caller (để hiển thị)
        var current = await GetBucketAvailableAsync(bucketId, ct);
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

        await NotifySeatChangesAsync(units.Select(u => u.Id).ToArray(),
            units[0].ShowId, InventoryUnitStatus.Sold, null, ct);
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

        await NotifySeatChangesAsync(expiredIds, showIds.FirstOrDefault()?.ShowId ?? Guid.Empty,
            InventoryUnitStatus.Available, null, ct);

        return updated;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async Task<int> GetBucketAvailableAsync(Guid bucketId, CancellationToken ct)
    {
        var bucket = await _db.InventoryBuckets
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == bucketId, ct);
        return bucket?.Available ?? 0;
    }

    private async Task NotifySeatChangesAsync(
        IReadOnlyCollection<Guid> unitIds, Guid showId, InventoryUnitStatus newStatus, DateTime? expiresAt, CancellationToken ct)
    {
        if (unitIds.Count == 0) return;

        // Version thật từ DB (tăng sau UPDATE) — dùng cho FE dedupe.
        // KHÔNG dùng expiresAt.Ticks (bug cũ: 2 lần giữ cùng ghế cùng expiresAt → cùng Version → FE bỏ update).
        var versions = await _db.InventoryUnits
            .AsNoTracking()
            .Where(u => unitIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Version })
            .ToDictionaryAsync(x => x.Id, x => x.Version, ct);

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
