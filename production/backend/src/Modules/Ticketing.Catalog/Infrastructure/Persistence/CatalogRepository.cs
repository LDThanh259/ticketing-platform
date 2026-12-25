using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Models.Paging;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Npgsql;

namespace Ticketing.Catalog.Infrastructure.Persistence;

/// <summary>
/// EF implementation cho ICatalogRepository.
/// Load Event aggregate kèm Shows → TicketTypes (aggregate root boundary).
/// </summary>
public sealed class CatalogRepository : ICatalogRepository
{
    private readonly CatalogDbContext _db;
    private Core.Contracts.MapDefinition.IMapVersionReader? _legacyMapVersions;

    public Core.Contracts.MapDefinition.IMapVersionReader? LegacyMapVersions
    {
        get => _legacyMapVersions;
        set => _legacyMapVersions = value;
    }

    public CatalogRepository(
        CatalogDbContext db,
        Core.Contracts.MapDefinition.IMapVersionReader? legacyMapVersions = null)
    {
        _db = db;
        _legacyMapVersions = legacyMapVersions;
    }

    public async Task<Venue?> GetVenueByIdAsync(Guid id, CancellationToken ct = default)
        => await _db.Venues.FirstOrDefaultAsync(v => v.Id == id, ct);

    public async Task<List<Venue>> GetVenuesInOrganizationAsync(Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return await _db.Venues.AsNoTracking()
            .Where(v => v.OrganizationId == organizationId)
            .OrderBy(v => v.Name)
            .ToListAsync(ct);
    }

    public async Task<List<Venue>> GetVenuesForOrganizerAsync(Guid organizerId, Guid organizationId, CancellationToken ct = default)
        => await _db.Venues.AsNoTracking()
            .Where(v => v.OrganizerId == organizerId && v.OrganizationId == organizationId)
            .OrderBy(v => v.Name)
            .ToListAsync(ct);

    public async Task<bool> UpdateVenueWithLockAsync(
        Guid venueId, Action<Venue> update, CancellationToken ct = default)
    {
        if (!_db.Database.IsRelational())
        {
            var venue = await GetVenueByIdAsync(venueId, ct);
            if (venue is null) return false;
            update(venue);
            await SaveChangesAsync(ct);
            return true;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            // Keep the venue-first lock order shared by event and map writes.
            var lockedVenue = await _db.Venues
                .FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {venueId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (lockedVenue is null)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            update(lockedVenue);
            await SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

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

    public Task<Guid?> GetShowIdForTicketTypeAsync(Guid ticketTypeId, CancellationToken ct = default)
        => _db.TicketTypes.AsNoTracking()
            .Where(ticket => ticket.Id == ticketTypeId)
            .Select(ticket => (Guid?)ticket.ShowId)
            .FirstOrDefaultAsync(ct);

    // Projection hẹp cho mapper: endpoint show/ticket-type trả DTO lẻ, không tải cả
    // aggregate (kèm shows + ticket types) chỉ để lấy một chuỗi currency. JOIN tường minh
    // vì TicketType/Show không có navigation property ngược lên Show/Event.
    public Task<string?> GetEventCurrencyByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default) =>
        (from ticket in _db.TicketTypes.AsNoTracking()
         join show in _db.Shows.AsNoTracking() on ticket.ShowId equals show.Id
         join catalogEvent in _db.Events.AsNoTracking() on show.EventId equals catalogEvent.Id
         where ticket.Id == ticketTypeId
         select catalogEvent.Currency)
        .FirstOrDefaultAsync(ct);

    public Task<string?> GetEventCurrencyByShowIdAsync(Guid showId, CancellationToken ct = default) =>
        (from show in _db.Shows.AsNoTracking()
         join catalogEvent in _db.Events.AsNoTracking() on show.EventId equals catalogEvent.Id
         where show.Id == showId
         select catalogEvent.Currency)
        .FirstOrDefaultAsync(ct);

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

    public async Task<Event?> GetEventInOrganizationAsync(Guid id, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        return await _db.Events
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .FirstOrDefaultAsync(e => e.Id == id && e.OrganizationId == organizationId, ct);
    }

    public Task<EventOwnership?> GetEventOwnershipAsync(Guid id, CancellationToken ct = default) =>
        _db.Events.AsNoTracking().Where(e => e.Id == id)
            .Select(e => new EventOwnership(e.Id, e.OrganizerId, e.OrganizationId))
            .FirstOrDefaultAsync(ct);

    public Task<Guid?> GetEventIdByShowIdAsync(Guid showId, CancellationToken ct = default) =>
        _db.Shows.AsNoTracking().Where(s => s.Id == showId).Select(s => (Guid?)s.EventId).FirstOrDefaultAsync(ct);

    public Task<Guid?> GetEventIdByTicketTypeIdAsync(Guid ticketTypeId, CancellationToken ct = default) =>
        (from ticketType in _db.TicketTypes.AsNoTracking()
         join show in _db.Shows.AsNoTracking() on ticketType.ShowId equals show.Id
         where ticketType.Id == ticketTypeId
         select (Guid?)show.EventId).FirstOrDefaultAsync(ct);

    public async Task<List<Event>> GetEventsInOrganizationByIdsAsync(
        IReadOnlyCollection<Guid> eventIds, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (eventIds.Count == 0) return [];
        var ids = eventIds.Distinct().ToArray();
        return await _db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .Where(e => ids.Contains(e.Id) && e.OrganizationId == organizationId)
            .ToListAsync(ct);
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

    public async Task<List<Event>> GetEventsForOrganizerByIdsAsync(
        IReadOnlyCollection<Guid> eventIds, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        if (eventIds.Count == 0) return [];
        var ids = eventIds.Distinct().ToArray();
        return await _db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .Where(e => ids.Contains(e.Id) && e.OrganizerId == organizerId && e.OrganizationId == organizationId)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Lọc + đếm + phân trang ở DB cho danh sách Ban tổ chức. `where` và `LongCount` chạy
    /// trên cùng một IQueryable nên totalCount luôn khớp với items trả về — tải hết
    /// events về rồi lọc ở client là chính lỗi endpoint này sinh ra để tránh.
    /// </summary>
    public async Task<PagedResult<EventDto>> SearchOrganizerEventsAsync(
        Application.Queries.OrganizerEventFilter filter, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, Application.Queries.OrganizerEventQueries.MaxPageSize);

        var query = ApplyOrganizerScope(_db.Events.AsNoTracking(), filter, organizerId, organizationId);
        query = ApplyOrganizerStatus(query, filter.Status, filter.NowUtc);

        // Id là tiebreaker bắt buộc: CreatedAt/StartAt/Title đều có thể trùng giữa hai
        // event, và thứ tự không ổn định làm trang N+1 lặp lại phần tử đã thấy ở trang N.
        var ordered = filter.Sort switch
        {
            "start_asc" => query.OrderBy(e => e.StartAt).ThenBy(e => e.Id),
            "start_desc" => query.OrderByDescending(e => e.StartAt).ThenBy(e => e.Id),
            "title_asc" => query.OrderBy(e => e.Title).ThenBy(e => e.Id),
            _ => query.OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id),
        };

        var totalCount = await ordered.LongCountAsync(ct);
        var events = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows).ThenInclude(s => s.TicketTypes)
            .ToListAsync(ct);

        return new PagedResult<EventDto>(
            events.Select(e => e.ToDto()).ToList(), totalCount, page, pageSize);
    }

    public async Task<Application.Queries.OrganizerEventFacets> CountOrganizerEventFacetsAsync(
        Application.Queries.OrganizerEventFilter filter, Guid organizerId, Guid organizationId, CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty) throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        // Cùng phạm vi với danh sách (từ khóa, địa điểm, thời gian) nhưng không áp tab.
        var query = ApplyOrganizerScope(_db.Events.AsNoTracking(), filter, organizerId, organizationId);

        var nowUtc = filter.NowUtc;
        var groups = await query
            .GroupBy(e => new { e.Status, Ended = e.EndAt < nowUtc, Started = e.StartAt <= nowUtc })
            .Select(g => new { g.Key.Status, g.Key.Ended, g.Key.Started, Count = g.Count() })
            .ToListAsync(ct);

        int Count(Func<EventStatus, bool, bool, bool> match) => groups.Where(g => match(g.Status, g.Ended, g.Started)).Sum(g => g.Count);
        // Cùng định nghĩa với ApplyOrganizerStatus bên dưới.
        var onSale = Count((s, ended, started) => s == EventStatus.Published && !ended && !started);
        var live = Count((s, ended, started) => s == EventStatus.Published && !ended && started);
        var past = Count((s, ended, _) => s == EventStatus.Completed || (s == EventStatus.Published && ended));
        var pending = Count((s, _, _) => s == EventStatus.PendingReview);
        var draft = Count((s, _, _) => s == EventStatus.Draft);
        var cancelled = Count((s, _, _) => s == EventStatus.Cancelled);
        return new Application.Queries.OrganizerEventFacets(
            groups.Sum(g => g.Count), onSale + live, past, pending, draft, cancelled, onSale, live);
    }

    /// <summary>
    /// Phạm vi chung của danh sách và facet: sự kiện của chính organizer trong tổ chức, từ khóa
    /// tiêu đề, địa điểm, và khoảng thời gian diễn giao với [From, To).
    /// </summary>
    private static IQueryable<Event> ApplyOrganizerScope(
        IQueryable<Event> query, Application.Queries.OrganizerEventFilter filter, Guid organizerId, Guid organizationId)
    {
        if (filter.VisibleEventIds is { } visible)
        {
            var ids = visible.ToArray();
            query = query.Where(e => ids.Contains(e.Id) && e.OrganizationId == organizationId);
        }
        else
        {
            query = query.Where(e => e.OrganizerId == organizerId && e.OrganizationId == organizationId);
        }
        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var q = filter.Q.Trim().ToLowerInvariant();
            query = query.Where(e => e.Title.ToLower().Contains(q));
        }
        if (filter.VenueId is { } venueId) query = query.Where(e => e.VenueId == venueId);
        if (filter.From is { } from) query = query.Where(e => e.EndAt >= from);
        if (filter.To is { } to) query = query.Where(e => e.StartAt < to);
        return query;
    }

    /// <summary>
    /// Ngữ nghĩa tab, theo EventStatus + mốc UTC <c>NowUtc</c>:
    /// <list type="bullet">
    /// <item><c>draft</c> / <c>pending</c> / <c>cancelled</c> — so khớp thẳng 1 trạng thái.</item>
    /// <item><c>upcoming</c> — Published và chưa kết thúc (<c>EndAt &gt;= now</c>).</item>
    /// <item><c>past</c> — Completed, hoặc Published đã qua <c>EndAt</c>. Cancelled KHÔNG
    /// thuộc nhóm này: hủy không phải đã diễn ra, nên nó có tab riêng.</item>
    /// </list>
    /// </summary>
    private static IQueryable<Event> ApplyOrganizerStatus(
        IQueryable<Event> query, string? status, DateTime nowUtc) => status switch
    {
        Application.Queries.OrganizerEventStatus.Draft =>
            query.Where(e => e.Status == EventStatus.Draft),
        Application.Queries.OrganizerEventStatus.Pending =>
            query.Where(e => e.Status == EventStatus.PendingReview),
        Application.Queries.OrganizerEventStatus.Cancelled =>
            query.Where(e => e.Status == EventStatus.Cancelled),
        Application.Queries.OrganizerEventStatus.Upcoming =>
            query.Where(e => e.Status == EventStatus.Published && e.EndAt >= nowUtc),
        Application.Queries.OrganizerEventStatus.OnSale =>
            query.Where(e => e.Status == EventStatus.Published && e.StartAt > nowUtc),
        Application.Queries.OrganizerEventStatus.Live =>
            query.Where(e => e.Status == EventStatus.Published && e.StartAt <= nowUtc && e.EndAt >= nowUtc),
        Application.Queries.OrganizerEventStatus.Past =>
            query.Where(e => e.Status == EventStatus.Completed
                || (e.Status == EventStatus.Published && e.EndAt < nowUtc)),
        _ => query,
    };

    public async Task<List<Event>> GetPublicEventsAsync(CancellationToken ct = default)
        => await OrderPublicEvents(_db.Events
            .AsNoTracking()
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .Where(e => e.Status == EventStatus.Published || e.Status == EventStatus.Completed), DateTime.UtcNow)
            .ToListAsync(ct);

    public Task<bool> HasPublicEventForVenueAsync(Guid venueId, CancellationToken ct = default)
        => _db.Events.AsNoTracking().AnyAsync(e => e.VenueId == venueId
            && e.Mode == EventMode.Offline
            && (e.Status == EventStatus.Published || e.Status == EventStatus.Completed)
            && e.Shows.Any(show => _db.ShowMaps.Any(map => map.ShowId == show.Id)
                && show.Status != ShowStatus.Cancelled), ct);

    public async Task<IReadOnlyList<Guid>> GetPublicAssignedMapVersionIdsAsync(
        Guid venueId,
        CancellationToken ct = default)
    {
        var query = from show in _db.Shows.AsNoTracking()
                    join eventAggregate in _db.Events.AsNoTracking()
                        on show.EventId equals eventAggregate.Id
                    where eventAggregate.VenueId == venueId
                        && eventAggregate.Mode == EventMode.Offline
                        && (eventAggregate.Status == EventStatus.Published
                            || eventAggregate.Status == EventStatus.Completed)
                        && show.Status != ShowStatus.Cancelled
                        && show.MapVersionId != null
                    select show.MapVersionId!.Value;
        return await query.Distinct().ToListAsync(ct);
    }

    public async Task<Ticketing.Core.Contracts.MapDefinition.VenueMapDto?> GetShowMapAsync(
        Guid showId, CancellationToken ct = default)
    {
        var map = await _db.ShowMaps.AsNoTracking().AsSplitQuery()
            .FirstOrDefaultAsync(x => x.ShowId == showId, ct);
        return map is null ? null : ShowMapService.ReadValidated(map);
    }

    public async Task MaterializeLegacyShowMapAsync(Guid showId,
        Ticketing.Core.Contracts.MapDefinition.VenueMapDto snapshot, CancellationToken ct = default)
    {
        Ticketing.Core.Contracts.MapDefinition.MapSnapshotValidator.Validate(snapshot);
        var map = await _db.ShowMaps.AsSplitQuery().FirstOrDefaultAsync(m => m.ShowId == showId, ct);
        if (map is null)
        {
            map = ShowMap.Create(showId, null, "{}");
            _db.ShowMaps.Add(map);
        }
        ShowMapService.ReplaceContent(map, snapshot, null);
    }

    public async Task<IReadOnlyList<string>> GetPublicShowMapImageUrlsAsync(
        Guid venueId, CancellationToken ct = default)
        => await (from image in _db.ShowMapImages.AsNoTracking()
                  join map in _db.ShowMaps.AsNoTracking() on image.ShowId equals map.ShowId
                  join show in _db.Shows.AsNoTracking() on map.ShowId equals show.Id
                  join e in _db.Events.AsNoTracking() on show.EventId equals e.Id
                  where e.VenueId == venueId
                      && e.Mode == Domain.Enums.EventMode.Offline
                      && (e.Status == Domain.Enums.EventStatus.Published
                          || e.Status == Domain.Enums.EventStatus.Completed)
                      && show.Status != Domain.Enums.ShowStatus.Cancelled
                  select image.ImageUrl)
            .Distinct()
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
        var now = DateTime.UtcNow;
        var query = BuildPublicEventQuery(filter, now);

        var totalCount = await query.LongCountAsync(ct);
        var orderedQuery = OrderPublicEvents(query, now, filter.Sort == "trending");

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

    /// <summary>
    /// Toàn bộ tập public đã khớp bộ lọc, theo thứ tự mặc định, nhưng CHỈ id sự kiện và id show:
    /// đủ để chấm điểm trending mà không nạp aggregate (show + ticket type + category) của mọi sự kiện.
    /// </summary>
    public async Task<IReadOnlyList<PublicEventShowRef>> ListPublicEventShowRefsAsync(
        Application.Queries.PublicEventFilter filter, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var rows = await OrderPublicEvents(BuildPublicEventQuery(filter, now), now, filter.Sort == "trending")
            .Select(e => new { e.Id, ShowIds = e.Shows.Select(s => s.Id).ToList() })
            .ToListAsync(ct);
        return rows.Select(row => new PublicEventShowRef(row.Id, row.ShowIds)).ToList();
    }

    /// <summary>DTO public của đúng các id được yêu cầu, giữ nguyên thứ tự truyền vào.</summary>
    public async Task<IReadOnlyList<PublicEventDto>> GetPublicEventDtosByIdsAsync(
        IReadOnlyList<Guid> eventIds, CancellationToken ct = default)
    {
        if (eventIds.Count == 0) return [];
        var ids = eventIds.Distinct().ToArray();
        var events = await _db.Events
            .AsNoTracking()
            .Where(e => ids.Contains(e.Id)
                && (e.Status == EventStatus.Published || e.Status == EventStatus.Completed))
            .AsSplitQuery()
            .Include(e => e.CategoryAssignments).ThenInclude(a => a.Category)
            .Include(e => e.Shows)
            .ThenInclude(s => s.TicketTypes)
            .ToListAsync(ct);
        var byId = events.ToDictionary(e => e.Id);
        return eventIds
            .Where(byId.ContainsKey)
            .Select(id => byId[id].ToPublicDto())
            .ToList();
    }

    private IQueryable<Event> BuildPublicEventQuery(Application.Queries.PublicEventFilter filter, DateTime now)
    {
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
        if (filter.Ongoing)
        {
            query = query.Where(e => e.Status == EventStatus.Published
                && e.Shows.Any(s => s.Status == ShowStatus.Ongoing
                    && s.StartAt <= now && s.EndAt > now));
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

        return query;
    }

    // All lifecycle groups are contiguous before Skip/Take. A multi-show event's
    // next active show, not its first historical show, determines upcoming order.
    private static IOrderedQueryable<Event> OrderPublicEvents(IQueryable<Event> query, DateTime now, bool trending = false)
    {
        var ordered = query
            .OrderBy(e => e.Status == EventStatus.Published
                && e.Shows.Any(s => s.Status == ShowStatus.Ongoing && s.StartAt <= now && s.EndAt > now) ? 0
                : e.Status == EventStatus.Published
                    && e.Shows.Any(s => (s.Status == ShowStatus.Scheduled || s.Status == ShowStatus.Ongoing) && s.EndAt > now) ? 1 : 2)
            .ThenBy(e => e.Status == EventStatus.Published
                && e.Shows.Any(s => s.Status == ShowStatus.Ongoing && s.StartAt <= now && s.EndAt > now)
                    ? (DateTime?)e.EndAt : null)
            .ThenBy(e => e.Status == EventStatus.Published
                ? e.Shows.Where(s => (s.Status == ShowStatus.Scheduled || s.Status == ShowStatus.Ongoing) && s.EndAt > now)
                    .Min(s => (DateTime?)s.StartAt)
                : null);

        if (trending)
            ordered = ordered.ThenByDescending(e => e.Shows.Any(s => s.TicketTypes.Any(t => t.Status == TicketTypeStatus.OnSale)));
        return ordered.ThenByDescending(e => e.StartAt).ThenBy(e => e.Id);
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

    public async Task AddEventWithSourceAsync(
        Event eventAggregate, CatalogEventSource? source, CancellationToken ct = default)
    {
        await _db.Events.AddAsync(eventAggregate, ct);
        if (source is not null)
            await _db.EventSources.AddAsync(source, ct);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
            && source is not null && pg.TableName is "events" or "ticketbox_import_sources")
        {
            _db.ChangeTracker.Clear();
            throw new ConflictException(
                BusinessErrorCodes.EventNotEditable,
                "This external source is already registered. Look it up and resume the existing import.");
        }
    }

    public Task<List<string>> RegisteredTicketboxIdsAsync(string[] ids, CancellationToken ct)
        => _db.EventSources.Where(x => x.Provider == "ticketbox.vn" && ids.Contains(x.SourceId))
            .Select(x => x.SourceId).OrderBy(id => id).ToListAsync(ct);

    public async Task<CatalogEventSource?> GetImportSourceAsync(
        string provider, string sourceId, Guid organizationId, CancellationToken ct = default)
        => await _db.EventSources
            .Include(x => x.Event).ThenInclude(x => x.Shows).ThenInclude(x => x.TicketTypes)
            .FirstOrDefaultAsync(x => x.Provider == provider
                && x.SourceId == sourceId
                && x.OrganizationId == organizationId, ct);

    public async Task<List<EventCategory>> GetCategoriesBySlugsAsync(
        IEnumerable<string> slugs, CancellationToken ct = default)
    {
        var requested = slugs.Distinct(StringComparer.Ordinal).ToArray();
        return await _db.EventCategories
            .Where(category => requested.Contains(category.Slug) && category.IsActive)
            .OrderBy(category => category.SortOrder)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Danh mục cho menu public: đang bật (IsActive), có ít nhất một sự kiện công
    /// khai (Published/Completed) và sắp theo SortOrder. Danh mục chỉ có nháp sẽ
    /// dẫn tới trang catalog rỗng nên không đưa vào menu.
    /// </summary>
    public async Task<List<EventCategory>> ListCategoriesWithPublicEventsAsync(CancellationToken ct = default)
    {
        var categories = await _db.EventCategories.AsNoTracking()
            .Where(category => category.IsActive)
            .OrderBy(category => category.SortOrder)
            .ThenBy(category => category.Slug)
            .ToListAsync(ct);

        // Bảng rỗng (chưa seed, hoặc DB InMemory của dev/test): rơi về
        // CategoryCatalog — nguồn canonical của backend — để menu không mất mục.
        if (categories.Count == 0)
        {
            return CategoryCatalog.All
                .Select((category, index) => EventCategory.Create(category.Slug, category.Name, index))
                .ToList();
        }

        var categoryIdsWithPublicEvents = await (
            from assignment in _db.EventCategoryAssignments.AsNoTracking()
            join eventAggregate in _db.Events.AsNoTracking() on assignment.EventId equals eventAggregate.Id
            where eventAggregate.Status == EventStatus.Published
                || eventAggregate.Status == EventStatus.Completed
            select assignment.CategoryId).Distinct().ToListAsync(ct);

        return categories.Where(category => categoryIdsWithPublicEvents.Contains(category.Id)).ToList();
    }

    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsTicketConstraintCollision(ex))
        {
            throw new ConflictException(
                BusinessErrorCodes.ShowNotEditable,
                "Ticket type identifier or seat allocation is already in use.");
        }
    }

    public async Task CommitEventAsync(
        Guid eventId,
        Guid? venueId,
        Func<Event?, Task> prepare,
        Func<Event?, NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox,
        CancellationToken ct = default,
        Guid? targetVenueId = null)
    {
        if (!_db.Database.IsRelational())
        {
            // ponytail: EF InMemory has no row locks; the relational path is the
            // production serialization point. Preserve explicit changes, but reload
            // a clean aggregate so a preflight race cannot leak a stale map version.
            var hasPendingChanges = _db.ChangeTracker.Entries()
                .Any(entry => entry.State != EntityState.Unchanged && entry.State != EntityState.Detached);
            if (!hasPendingChanges) _db.ChangeTracker.Clear();
            var aggregate = await GetEventByIdAsync(eventId, ct);
            if (aggregate is not null && aggregate.VenueId != venueId && aggregate.VenueId != targetVenueId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event venue changed; reload before continuing.");
            await prepare(aggregate);
            await _db.SaveChangesAsync(ct);
            await writeOutbox(aggregate, null, null);
            return;
        }

        // ponytail: a small retry handles PostgreSQL serialization/deadlock
        // aborts without hiding permanent business errors. The venue/event row
        // locks below are the single serialization point for Catalog mutations.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await CommitRelationalAsync(eventId, venueId, targetVenueId, prepare, writeOutbox, ct);
                return;
            }
            catch (DbUpdateException ex) when (IsTicketConstraintCollision(ex))
            {
                throw new ConflictException(
                    BusinessErrorCodes.ShowNotEditable,
                    "A ticket type with the same id or seat-map section already exists for this show.");
            }
            catch (Exception ex) when (attempt < 2 && IsRetryablePostgresFailure(ex))
            {
                _db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), ct);
            }
        }
    }

    private async Task CommitRelationalAsync(
        Guid eventId,
        Guid? venueId,
        Guid? targetVenueId,
        Func<Event?, Task> prepare,
        Func<Event?, NpgsqlConnection?, NpgsqlTransaction?, Task> writeOutbox,
        CancellationToken ct)
    {
        // BeginTransactionAsync opens the connection itself — no manual OpenConnectionAsync,
        // or the open would outlive this transaction and pin a pool slot for the whole scope.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            _db.ChangeTracker.Clear();
            // Match VenueMapService's venue-first lock so a live-map save cannot
            // commit between the final publish validation and this transaction.
            // A draft may move venues: lock both endpoints in stable order first.
            var lockVenueIds = new[] { venueId, targetVenueId }
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            foreach (var lockVenueId in lockVenueIds)
            {
                await _db.Venues
                    .FromSqlInterpolated($"SELECT * FROM venues WHERE \"Id\" = {lockVenueId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            var locked = await _db.Events
                .FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {eventId} FOR UPDATE")
                .SingleOrDefaultAsync(ct);
            if (locked is not null && locked.VenueId != venueId && locked.VenueId != targetVenueId)
                throw new ConflictException(BusinessErrorCodes.EventNotPublishable, "Event venue changed; reload before continuing.");
            var aggregate = locked is null ? null : await GetEventByIdAsync(eventId, ct);
            await prepare(aggregate);
            await _db.SaveChangesAsync(ct);
            var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
            await writeOutbox(aggregate, connection, (NpgsqlTransaction)transaction.GetDbTransaction());
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

    // Giữ danh sách này khớp với thông điệp lỗi ngay dưới: nếu một unique index của
    // ticket_types va nhau mà không nằm trong đây, client nhận 500 thay vì 409.
    private static bool IsTicketConstraintCollision(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: "23505",
            ConstraintName: "PK_ticket_types"
                or "ticket_types_pkey"
                or "PK_ticket_type_seat_allocations"
                or "IX_ticket_types_ShowId_SeatMapSectionId"
        };

    private static bool IsRetryablePostgresFailure(Exception exception) =>
        exception switch
        {
            PostgresException { SqlState: "40001" or "40P01" } => true,
            DbUpdateException { InnerException: PostgresException { SqlState: "40001" or "40P01" } } => true,
            _ => false,
        };
}
