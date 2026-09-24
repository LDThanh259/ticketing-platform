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
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<Event?> GetEventByShowIdAsync(Guid showId, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Shows.Any(s => s.Id == showId), ct);

    public async Task<Event?> GetEventByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default)
        => await _db.Events
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(
                e => e.Shows.Any(s => s.TicketTypes.Any(t => t.Id == ticketTypeId)), ct);

    public async Task<Event?> GetEventForOrganizerAsync(Guid id, Guid organizerId, Guid organizationId = default, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return await _db.Events
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Id == id && e.OrganizerId == organizerId && e.OrganizationId == organizationId, ct);
    }

    public async Task<List<Event>> GetEventsForOrganizerAsync(Guid organizerId, Guid organizationId = default, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return await _db.Events
            .AsNoTracking()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Where(e => e.OrganizerId == organizerId && e.OrganizationId == organizationId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<List<Event>> GetPublicEventsAsync(CancellationToken ct = default)
        => await _db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .Where(e => e.Status == EventStatus.Published || e.Status == EventStatus.Completed)
            .OrderByDescending(e => e.StartAt)
            .ToListAsync(ct);

    public async Task<List<Event>> GetAllEventsForAdminAsync(CancellationToken ct = default)
        => await _db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .OrderByDescending(e => e.CreatedAt)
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
                || e.CategoryAssignments.Any(a => a.Category.Slug.Contains(q))
                || (e.Category != null && e.Category.ToLower().Contains(q)));
        }
        if (filter.CategorySlugs.Count > 0)
        {
            var legacyNames = filter.CategorySlugs
                .SelectMany(LegacyCategoryNames)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            query = query.Where(e => e.CategoryAssignments
                .Any(a => filter.CategorySlugs.Contains(a.Category.Slug))
                || (e.Category != null && legacyNames.Contains(e.Category.ToLower())));
        }
        if (filter.Uncategorized)
        {
            query = query.Where(e => !e.CategoryAssignments.Any());
        }
        if (filter.Featured)
        {
            query = query.Where(e => e.IsFeatured);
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
        var orderedQuery = filter.Sort == "trending"
            ? query
                // ponytail: ticket sales are not persisted here, so OnSale is a stable trending proxy.
                .OrderByDescending(e => e.Shows.Any(s => s.TicketTypes.Any(t => t.Status == TicketTypeStatus.OnSale)))
                .ThenBy(e => e.StartAt)
                .ThenBy(e => e.Id)
            : query.OrderByDescending(e => e.StartAt).ThenBy(e => e.Id);

        var events = await orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .ToListAsync(ct);

        return new PagedResult<PublicEventDto>(
            events.Select(e => e.ToPublicDto()).ToList(), totalCount, page, pageSize);
    }

    private static IEnumerable<string> LegacyCategoryNames(string slug)
        => slug switch
        {
            "live-music" => ["music", "nhạc sống"],
            "stage-art" => ["art", "sân khấu & nghệ thuật"],
            "sport" => ["sport", "thể thao"],
            "workshop" => ["workshop", "hội thảo", "hội thảo & workshop"],
            _ => []
        };

    public async Task AddEventAsync(Event eventAggregate, CancellationToken ct = default)
    {
        await _db.Events.AddAsync(eventAggregate, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<List<EventCategory>> GetCategoriesBySlugsAsync(
        IEnumerable<string> slugs, CancellationToken ct = default)
    {
        var requested = slugs.Distinct(StringComparer.Ordinal).ToArray();
        return await _db.EventCategories
            .Where(category => requested.Contains(category.Slug) && category.IsActive)
            .OrderBy(category => category.SortOrder)
            .ToListAsync(ct);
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
