using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Models.Paging;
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

    public async Task<PagedResult<PublicEventDto>> SearchPublicEventsAsync(
        Application.Queries.PublicEventFilter filter, CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, Application.Queries.PublicEventQueries.MaxPageSize);
        var query = _db.Events
            .AsNoTracking()
            .Where(e => e.Status == EventStatus.Published || e.Status == EventStatus.Completed);

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var q = filter.Q.Trim().ToLowerInvariant();
            query = query.Where(e => e.Title.ToLower().Contains(q)
                || (e.Category != null && e.Category.ToLower().Contains(q)));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            var category = filter.Category.Trim().ToLowerInvariant();
            query = query.Where(e => e.Category != null && e.Category.ToLower() == category);
        }
        if (filter.From is { } from)
        {
            query = query.Where(e => e.StartAt >= from.ToUniversalTime());
        }
        if (filter.To is { } to)
        {
            var exclusiveEnd = to.ToUniversalTime().Date.AddDays(1);
            query = query.Where(e => e.StartAt < exclusiveEnd);
        }

        var totalCount = await query.LongCountAsync(ct);
        var events = await query
            .OrderByDescending(e => e.StartAt)
            .ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .ToListAsync(ct);

        return new PagedResult<PublicEventDto>(
            events.Select(e => e.ToPublicDto()).ToList(), totalCount, page, pageSize);
    }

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
