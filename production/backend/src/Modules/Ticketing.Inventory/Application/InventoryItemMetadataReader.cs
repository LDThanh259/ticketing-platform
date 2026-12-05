using Microsoft.EntityFrameworkCore;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Implementation của <see cref="IInventoryItemMetadataReader"/> — đọc InventoryUnit và
/// InventoryBucket trong chính DbContext của module. Đăng ký trong AddInventoryModule.
/// </summary>
public sealed class InventoryItemMetadataReader(
    InventoryDbContext db, ICrossModuleUnitOfWork uow) : IInventoryItemMetadataReader
{
    public async Task<IReadOnlyDictionary<Guid, InventorySeatMetadata>> GetSeatsAsync(
        IReadOnlyCollection<Guid> inventoryUnitIds,
        CancellationToken cancellationToken = default)
    {
        var ids = inventoryUnitIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, InventorySeatMetadata>();

        EnlistWhenTransactionIsActive();
        var rows = await db.InventoryUnits.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new InventorySeatMetadata(u.Id, u.ShowId, u.TicketTypeId, u.RowLabel, u.SeatNumber, u.SeatDefinitionId))
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.InventoryUnitId);
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> GetBucketTicketTypeIdsAsync(
        Guid showId, IReadOnlyCollection<Guid> bucketIds,
        CancellationToken cancellationToken = default)
    {
        var ids = bucketIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<Guid, Guid>();

        EnlistWhenTransactionIsActive();
        var rows = await db.InventoryBuckets.AsNoTracking()
            .Where(b => b.ShowId == showId && ids.Contains(b.Id))
            .Select(b => new { b.Id, b.TicketTypeId })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.Id, r => r.TicketTypeId);
    }

    private void EnlistWhenTransactionIsActive()
    {
        if (uow.Transaction is not null && db.Database.CurrentTransaction is null)
            uow.Enlist(db);
    }
}
