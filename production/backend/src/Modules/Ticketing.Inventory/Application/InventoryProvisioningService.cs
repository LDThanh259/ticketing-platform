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
/// Cả hai đường dùng INSERT ... ON CONFLICT DO NOTHING: một unique violation trong
/// transaction bao quanh sẽ abort transaction và làm replay trùng thất bại.
/// </summary>
public sealed class InventoryProvisioningService(InventoryDbContext db) : IInventoryProvisioningService
{
    public async Task<int> ProvisionSeatsAsync(
        Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats,
        CancellationToken ct = default)
    {
        if (seats.Count == 0)
            return 0;

        // Npgsql >= 6 không tự mở connection khi execute -> raw command cần connection
        // đang mở. Caller có transaction thì do transaction giữ; caller không có (vd test,
        // hay consumer gọi ngoài transaction) thì method tự mở và tự đóng lại.
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync(ct);
        try
        {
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
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }

    public async Task<Guid?> ProvisionGaBucketAsync(
        Guid showId, Guid ticketTypeId, int capacity,
        CancellationToken ct = default)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "GA capacity must be greater than zero.");

        // ON CONFLICT (như đường seat) thay vì insert rồi bắt DbUpdateException:
        // trong transaction bao quanh, một unique violation sẽ abort cả transaction
        // và mọi truy vấn sau đó đều lỗi 25P02 — replay trùng sẽ giết chết cả
        // message thay vì idempotent.
        // Npgsql >= 6 không tự mở connection -> xem ProvisionSeatsAsync.
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync(ct);
        try
        {
            var transaction = (NpgsqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction();

            var proposedId = Guid.NewGuid();
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO "inventory_buckets"
                        ("Id", "ShowId", "TicketTypeId", "SellableCapacity", "SoldQuantity", "HeldQuantity")
                    VALUES (@id, @showId, @ticketTypeId, @capacity, 0, 0)
                    ON CONFLICT ("TicketTypeId") DO NOTHING
                    RETURNING "Id"
                    """;
                insert.Parameters.Add(new NpgsqlParameter("id", proposedId));
                insert.Parameters.Add(new NpgsqlParameter("showId", showId));
                insert.Parameters.Add(new NpgsqlParameter("ticketTypeId", ticketTypeId));
                insert.Parameters.Add(new NpgsqlParameter("capacity", capacity));

                if (await insert.ExecuteScalarAsync(ct) is Guid insertedId)
                    return insertedId;
            }

            var winner = await db.InventoryBuckets
                .Where(b => b.TicketTypeId == ticketTypeId)
                .Select(b => new { b.Id, b.ShowId, b.SellableCapacity })
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(
                    $"Concurrent GA bucket conflict for ticket type {ticketTypeId}, but no winner row was found.");
            if (winner.ShowId != showId || winner.SellableCapacity != capacity)
            {
                throw new InvalidOperationException(
                    $"Existing GA bucket {winner.Id} does not match show/capacity for ticket type {ticketTypeId}.");
            }

            return winner.Id;
        }
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }
}
