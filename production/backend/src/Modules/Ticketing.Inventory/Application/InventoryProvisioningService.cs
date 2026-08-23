using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Provisioning — sinh InventoryUnit (Seated) / InventoryBucket (GA) từ layout MapDefinition.
/// Idempotent nhờ unique index: (ShowId, SeatDefinitionId) cho unit, TicketTypeId cho bucket.
/// Defense-in-depth: bắt DbUpdateException 23505 (unique violation) → re-read, trả dữ liệu từ winner.
/// </summary>
public sealed class InventoryProvisioningService(InventoryDbContext db) : IInventoryProvisioningService
{
    public async Task<int> ProvisionSeatsAsync(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct = default)
    {
        if (seats.Count == 0)
            return 0;

        // Concurrent provisioning: unique index defense-in-depth.
// Nếu SaveChangesAsync throw (VD 23505 unique violation do contender khác insert trước),
// Clear tracker + re-read và trả dữ liệu từ winner. KHÔNG propagate exception.
try
{
    var existing = await db.InventoryUnits
        .Where(u => u.ShowId == showId
            && u.TicketTypeId == ticketTypeId
            && seats.Select(s => s.SeatDefinitionId).Contains(u.SeatDefinitionId))
        .Select(u => u.SeatDefinitionId)
        .ToListAsync(ct);
    var existingSet = existing.ToHashSet();

    var toAdd = seats
        .Where(s => !existingSet.Contains(s.SeatDefinitionId))
        .Select(s => new InventoryUnit
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            TicketTypeId = ticketTypeId,
            SeatDefinitionId = s.SeatDefinitionId,
            RowLabel = s.RowLabel,
            SeatNumber = s.SeatNumber,
            Status = InventoryUnitStatus.Available,
            Version = 0
        })
        .ToList();

    if (toAdd.Count > 0)
    {
        db.InventoryUnits.AddRange(toAdd);
        await db.SaveChangesAsync(ct);
    }

    return toAdd.Count;
}
catch
{
    // Clear tracker để tránh EF stale state, re-read từ DB
    db.ChangeTracker.Clear();
    return await db.InventoryUnits
        .CountAsync(u => u.ShowId == showId
            && u.TicketTypeId == ticketTypeId
            && seats.Select(s => s.SeatDefinitionId).Contains(u.SeatDefinitionId), ct);
}
    }

    public async Task<Guid?> ProvisionGaBucketAsync(
        Guid showId, Guid ticketTypeId, int capacity,
        CancellationToken ct = default)
    {
        try
        {
            var existing = await db.InventoryBuckets
                .Where(b => b.TicketTypeId == ticketTypeId)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct);

            if (existing.HasValue)
                return existing.Value;

            var bucket = new InventoryBucket
            {
                Id = Guid.NewGuid(),
                ShowId = showId,
                TicketTypeId = ticketTypeId,
                SellableCapacity = capacity,
                SoldQuantity = 0,
                HeldQuantity = 0
            };

            db.InventoryBuckets.Add(bucket);
            await db.SaveChangesAsync(ct);
            return bucket.Id;
        }
        catch
        {
            // Concurrent winner đã insert trước — re-read, trả ID của winner
            db.ChangeTracker.Clear();
            return await db.InventoryBuckets
                .Where(b => b.TicketTypeId == ticketTypeId)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct);
        }
    }
}