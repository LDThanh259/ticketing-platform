using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Infrastructure.Persistence;

namespace Ticketing.Inventory.Application;

public sealed class ShowInventoryUsageProbe(InventoryDbContext db) : IShowInventoryUsageProbe
{
    public async Task<bool> HasInventoryAsync(Guid showId, CancellationToken cancellationToken = default)
        => await db.InventoryUnits.AsNoTracking().AnyAsync(x => x.ShowId == showId, cancellationToken)
            || await db.InventoryBuckets.AsNoTracking().AnyAsync(x => x.ShowId == showId, cancellationToken);
}
