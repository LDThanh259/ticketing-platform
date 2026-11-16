using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

/// <summary>Inventory snapshot scoped to shows already authorized by Catalog.</summary>
public sealed class OrganizerInventoryQueries(InventoryDbContext db)
{
    public sealed record TicketTypeInventory(
        Guid ShowId,
        Guid TicketTypeId,
        int Capacity,
        int Sold,
        int Held,
        int Available,
        int Blocked);

    public async Task<IReadOnlyList<TicketTypeInventory>> GetByShowIdsAsync(
        IReadOnlyCollection<Guid> showIds,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        var buckets = await db.InventoryBuckets.AsNoTracking()
            .Where(x => showIds.Contains(x.ShowId))
            .GroupBy(x => new { x.ShowId, x.TicketTypeId })
            .Select(g => new TicketTypeInventory(
                g.Key.ShowId,
                g.Key.TicketTypeId,
                g.Sum(x => x.SellableCapacity),
                g.Sum(x => x.SoldQuantity),
                g.Sum(x => x.HeldQuantity),
                g.Sum(x => x.SellableCapacity - x.SoldQuantity - x.HeldQuantity),
                0))
            .ToListAsync(ct);

        var seats = await db.InventoryUnits.AsNoTracking()
            .Where(x => showIds.Contains(x.ShowId))
            .GroupBy(x => new { x.ShowId, x.TicketTypeId })
            .Select(g => new TicketTypeInventory(
                g.Key.ShowId,
                g.Key.TicketTypeId,
                g.Count(),
                g.Count(x => x.Status == InventoryUnitStatus.Sold),
                g.Count(x => x.Status == InventoryUnitStatus.Held),
                g.Count(x => x.Status == InventoryUnitStatus.Available),
                g.Count(x => x.Status == InventoryUnitStatus.Blocked)))
            .ToListAsync(ct);

        return buckets.Concat(seats)
            .OrderBy(x => x.ShowId)
            .ThenBy(x => x.TicketTypeId)
            .ToArray();
    }
}
