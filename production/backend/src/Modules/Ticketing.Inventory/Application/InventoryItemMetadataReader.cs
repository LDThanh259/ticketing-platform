using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Implementation của <see cref="IInventoryItemMetadataReader"/> — đọc InventoryUnit và
/// InventoryBucket trong chính DbContext của module. Đăng ký trong AddInventoryModule.
/// </summary>
public sealed class InventoryItemMetadataReader(InventoryDbContext db) : IInventoryItemMetadataReader
{
    public async Task<IReadOnlyDictionary<Guid, InventorySeatMetadata>> GetSeatsAsync(
        IReadOnlyCollection<Guid> inventoryUnitIds,
        CancellationToken cancellationToken = default)
    {
        var ids = inventoryUnitIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, InventorySeatMetadata>();

        var rows = await db.InventoryUnits.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new InventorySeatMetadata(u.Id, u.TicketTypeId, u.RowLabel, u.SeatNumber))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.InventoryUnitId);
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> GetBucketTicketTypeIdsAsync(
        IReadOnlyCollection<Guid> bucketIds,
        CancellationToken cancellationToken = default)
    {
        var ids = bucketIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, Guid>();

        var rows = await db.InventoryBuckets.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new { b.Id, b.TicketTypeId })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.Id, r => r.TicketTypeId);
    }
}
