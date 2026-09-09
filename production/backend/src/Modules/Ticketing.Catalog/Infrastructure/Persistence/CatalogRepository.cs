using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Npgsql;

namespace Ticketing.Catalog.Infrastructure.Persistence;

/// <summary>
/// EF implementation cho ICatalogRepository.
/// Load Event aggregate kèm Shows → TicketTypes (aggregate root boundary).
/// </summary>
public sealed class CatalogRepository : ICatalogRepository
{
    private readonly CatalogDbContext _db;

    public CatalogRepository(CatalogDbContext db) => _db = db;

    public async Task<Venue?> GetVenueByIdAsync(Guid id, CancellationToken ct = default)
        => await _db.Venues.FirstOrDefaultAsync(v => v.Id == id, ct);

    public async Task AddVenueAsync(Venue venue, CancellationToken ct = default)
    {
        await _db.Venues.AddAsync(venue, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<Event?> GetEventByIdAsync(Guid id, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<Event?> GetEventByShowIdAsync(Guid showId, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Shows.Any(s => s.Id == showId), ct);

    public async Task<Event?> GetEventByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(
                e => e.Shows.Any(s => s.TicketTypes.Any(t => t.Id == ticketTypeId)), ct);

    public async Task<Event?> GetEventForOrganizerAsync(Guid id, Guid organizerId, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Id == id && e.OrganizerId == organizerId, ct);

    public async Task<List<Event>> GetEventsForOrganizerAsync(Guid organizerId, CancellationToken ct = default)
        => await _db.Events
            .AsNoTracking()
            .Where(e => e.OrganizerId == organizerId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);

    public async Task<List<Event>> GetPublicEventsAsync(CancellationToken ct = default)
        => await _db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .Where(e => e.Status == EventStatus.Published || e.Status == EventStatus.Completed)
            .OrderByDescending(e => e.StartAt)
            .ToListAsync(ct);

    public async Task AddEventAsync(Event eventAggregate, CancellationToken ct = default)
    {
        await _db.Events.AddAsync(eventAggregate, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
        => await _db.SaveChangesAsync(ct);

    public async Task CommitWithOutboxAsync(Func<NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox, CancellationToken ct = default)
    {
        if (!_db.Database.IsRelational())
        {
            await _db.SaveChangesAsync(ct);
            await writeOutbox(null, null);
            return;
        }

        await _db.Database.OpenConnectionAsync(ct);
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            await _db.SaveChangesAsync(ct);
            var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
            await writeOutbox(connection, (NpgsqlTransaction)transaction.GetDbTransaction());
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }
}
