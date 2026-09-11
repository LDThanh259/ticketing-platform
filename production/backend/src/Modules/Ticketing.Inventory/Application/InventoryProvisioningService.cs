using Microsoft.EntityFrameworkCore;
using Npgsql;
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
    public Task<int> ProvisionSeatsAsync(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct = default) => ProvisionSeatsAsyncCore(showId, ticketTypeId, seats, ct, 0);

    private async Task<int> ProvisionSeatsAsyncCore(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct, int attempt)
    {
        if (seats.Count == 0)
            return 0;

        var seatIds = seats.Select(s => s.SeatDefinitionId).Distinct().ToArray();
        try
        {
            var existing = await db.InventoryUnits
                .Where(u => u.ShowId == showId
                    && u.TicketTypeId == ticketTypeId
                    && seatIds.Contains(u.SeatDefinitionId))
                .Select(u => u.SeatDefinitionId)
                .ToListAsync(ct);
            var existingSet = existing.ToHashSet();

            var toAdd = seats
                .Where(s => !existingSet.Contains(s.SeatDefinitionId))
                .GroupBy(s => s.SeatDefinitionId)
                .Select(g => g.First())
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
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winnerCount = await db.InventoryUnits
                .CountAsync(u => u.ShowId == showId
                    && u.TicketTypeId == ticketTypeId
                    && seatIds.Contains(u.SeatDefinitionId), ct);

            if (winnerCount == seatIds.Length)
                return 0;

            throw new InvalidOperationException(
                $"Concurrent seat provisioning conflict for show {showId} ticket type {ticketTypeId}; winner has {winnerCount}/{seatIds.Length} seats.");
        }
        catch (Exception ex) when (IsDeadlock(ex) && attempt < 8)
        {
            db.ChangeTracker.Clear();
            await Task.Delay(TimeSpan.FromMilliseconds(50 * (attempt + 1)), ct);
            return await ProvisionSeatsAsyncCore(showId, ticketTypeId, seats, ct, attempt + 1);
        }
    }

    public async Task<Guid?> ProvisionGaBucketAsync(
        Guid showId, Guid ticketTypeId, int capacity,
        CancellationToken ct = default)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "GA capacity must be greater than zero.");

        try
        {
            var existing = await db.InventoryBuckets
                .Where(b => b.TicketTypeId == ticketTypeId)
                .Select(b => new { b.Id, b.ShowId, b.SellableCapacity })
                .FirstOrDefaultAsync(ct);

            if (existing is not null)
                return ValidateBucketWinner(existing.Id, existing.ShowId, existing.SellableCapacity);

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
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return await db.InventoryBuckets
                .Where(b => b.TicketTypeId == ticketTypeId)
                .Select(b => new { b.Id, b.ShowId, b.SellableCapacity })
                .FirstOrDefaultAsync(ct) is { } winner
                    ? ValidateBucketWinner(winner.Id, winner.ShowId, winner.SellableCapacity)
                    : throw new InvalidOperationException(
                        $"Concurrent GA bucket conflict for ticket type {ticketTypeId}, but no winner row was found.");
        }

        Guid ValidateBucketWinner(Guid id, Guid actualShowId, int actualCapacity)
        {
            if (actualShowId != showId || actualCapacity != capacity)
            {
                throw new InvalidOperationException(
                    $"Existing GA bucket {id} does not match show/capacity for ticket type {ticketTypeId}.");
            }

            return id;
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsDeadlock(Exception ex) =>
        ex is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }
        || ex.InnerException is not null && IsDeadlock(ex.InnerException);
}
