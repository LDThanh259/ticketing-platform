using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
    public async Task<int> ProvisionSeatsAsync(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct = default)
    {
        if (seats.Count == 0)
            return 0;

        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(ct);

        var transaction = (NpgsqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction();
        var inserted = 0;
        foreach (var seat in seats
            .GroupBy(s => s.SeatDefinitionId)
            .Select(g => g.First())
            .OrderBy(s => s.SeatDefinitionId))
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO "inventory_units"
                    ("Id", "ShowId", "TicketTypeId", "SeatDefinitionId", "RowLabel", "SeatNumber", "Status", "Version")
                VALUES (@id, @showId, @ticketTypeId, @seatDefinitionId, @rowLabel, @seatNumber, 'Available', 0)
                ON CONFLICT ("ShowId", "SeatDefinitionId") DO NOTHING
                RETURNING "Id"
                """;
            insert.Parameters.Add(new NpgsqlParameter("id", Guid.NewGuid()));
            insert.Parameters.Add(new NpgsqlParameter("showId", showId));
            insert.Parameters.Add(new NpgsqlParameter("ticketTypeId", ticketTypeId));
            insert.Parameters.Add(new NpgsqlParameter("seatDefinitionId", seat.SeatDefinitionId));
            insert.Parameters.Add(new NpgsqlParameter("rowLabel", seat.RowLabel));
            insert.Parameters.Add(new NpgsqlParameter("seatNumber", seat.SeatNumber));

            if (await insert.ExecuteScalarAsync(ct) is null)
            {
                await using var winner = connection.CreateCommand();
                winner.Transaction = transaction;
                winner.CommandText = """
                    SELECT "TicketTypeId"
                    FROM "inventory_units"
                    WHERE "ShowId" = @showId AND "SeatDefinitionId" = @seatDefinitionId
                    """;
                winner.Parameters.Add(new NpgsqlParameter("showId", showId));
                winner.Parameters.Add(new NpgsqlParameter("seatDefinitionId", seat.SeatDefinitionId));
                if (await winner.ExecuteScalarAsync(ct) is not Guid winnerTicketType || winnerTicketType != ticketTypeId)
                    throw new InvalidOperationException(
                        $"Existing inventory seat {seat.SeatDefinitionId} does not match ticket type {ticketTypeId}.");
            }
            else
            {
                inserted++;
            }
        }

        return inserted;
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
}
