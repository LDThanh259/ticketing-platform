using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Contracts;
using Ticketing.Core.Models.Paging;
using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Catalog.Application.Queries;

/// <summary>Bộ lọc public events, áp tại DB trước khi load aggregate.</summary>
public sealed record PublicEventFilter
{
    public string? Q { get; init; }
    public IReadOnlyList<string> CategorySlugs { get; init; } = [];
    public bool Featured { get; init; }
    public bool Uncategorized { get; init; }
    public bool Ongoing { get; init; }
    public string? Sort { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>
/// Truy vấn công khai: chỉ trả Event Published/Completed (public visibility).
/// </summary>
public sealed class PublicEventQueries
{
    private readonly ICatalogRepository _repository;
    private readonly IShowTrendingScoreReader? _trendingScores;

    public PublicEventQueries(
        ICatalogRepository repository,
        IShowTrendingScoreReader? trendingScores = null)
    {
        _repository = repository;
        _trendingScores = trendingScores;
    }

    /// <summary>Giới hạn cứng bất kể client truyền gì — chống unbounded response.</summary>
    public const int MaxPageSize = 100;

    public async Task<PagedResult<PublicEventDto>> SearchPublicEventsAsync(
        PublicEventFilter filter, CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var categorySlugs = filter.CategorySlugs
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .Select(slug => slug.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var sort = string.IsNullOrWhiteSpace(filter.Sort)
            ? null
            : filter.Sort.Trim().ToLowerInvariant();
        var normalized = filter with
        {
            CategorySlugs = filter.Uncategorized ? [] : categorySlugs,
            Sort = sort,
            Page = page,
            PageSize = pageSize
        };

        if (sort != "trending" || _trendingScores is null)
        {
            return await _repository.SearchPublicEventsAsync(normalized, ct);
        }

        // Trending sắp xếp theo điểm bán vé thật (Booking) TRƯỚC khi phân trang:
        // repository trả toàn bộ tập đã khớp theo thứ tự mặc định, ta gán điểm cho
        // từng sự kiện (tổng điểm các show của nó), sắp xếp lại ổn định rồi mới cắt trang.
        // Lỗi đọc điểm không được làm hỏng danh sách công khai — thiếu điểm thì mọi
        // sự kiện bằng 0 và thứ tự mặc định vẫn nguyên vẹn (xem IShowTrendingScoreReader).
        // Chỉ nạp id (sự kiện + show) của tập đã khớp — không nạp aggregate của mọi sự kiện —
        // rồi mới nạp đầy đủ đúng trang cần trả về.
        var asOf = DateTime.UtcNow;
        var refs = await _repository.ListPublicEventShowRefsAsync(normalized, ct);
        IReadOnlyDictionary<Guid, double> scores;
        try
        {
            var showIds = refs
                .SelectMany(e => e.ShowIds)
                .Distinct()
                .ToArray();
            scores = showIds.Length == 0
                ? new Dictionary<Guid, double>()
                : await _trendingScores.GetScoresAsync(showIds, asOf, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            scores = new Dictionary<Guid, double>();
        }

        var pageIds = refs
            .Select((item, index) => new
            {
                item.EventId,
                Index = index,
                Score = item.ShowIds.Sum(id => scores.GetValueOrDefault(id)),
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Index)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => x.EventId)
            .ToArray();
        var items = await _repository.GetPublicEventDtosByIdsAsync(pageIds, ct);
        return new PagedResult<PublicEventDto>(
            items.ToList(),
            refs.Count,
            page,
            pageSize);
    }

    public async Task<List<PublicEventDto>> GetPublicEventsAsync(CancellationToken ct = default)
    {
        var events = await _repository.GetPublicEventsAsync(ct);
        return events.Select(e => e.ToPublicDto()).ToList();
    }

    /// <summary>Danh mục có sự kiện công khai, sắp theo SortOrder — menu public render từ đây.</summary>
    public async Task<List<PublicEventCategoryDto>> GetCategoriesAsync(CancellationToken ct = default)
    {
        var categories = await _repository.ListCategoriesWithPublicEventsAsync(ct);
        return categories
            .Select(category => new PublicEventCategoryDto { Slug = category.Slug, Name = category.Name })
            .ToList();
    }

    public async Task<PublicEventDto> GetPublicEventAsync(Guid eventId, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventByIdAsync(eventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventId} not found.");

        if (!eventAggregate.Status.IsPubliclyVisible())
        {
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {eventId} is not public.");
        }

        return eventAggregate.ToPublicDto();
    }

    /// <summary>Resolve a show's own map only when its event is public.</summary>
    public async Task<VenueMapDto?> GetPublicShowMapAsync(
        Guid showId, ShowMapService showMaps, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventByShowIdAsync(showId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Show {showId} not found.");
        if (!eventAggregate.Status.IsPubliclyVisible())
        {
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Show {showId} is not public.");
        }

        var show = eventAggregate.Shows.FirstOrDefault(candidate => candidate.Id == showId)
            ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {showId} not found.");
        if (eventAggregate.Mode != Domain.Enums.EventMode.Offline
            || eventAggregate.VenueId is null
            || show.Status == Domain.Enums.ShowStatus.Cancelled)
        {
            return null;
        }

        var map = await showMaps.GetMapAsync(showId, ct);
        return map is not null && map.VenueId == eventAggregate.VenueId ? map : null;
    }

    public async Task<VenueMapDto?> GetPublicShowMapAsync(
        Guid showId, IMapVersionReader mapVersions, CancellationToken ct = default)
    {
        var aggregate = await _repository.GetEventByShowIdAsync(showId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Show {showId} not found.");
        if (!aggregate.Status.IsPubliclyVisible())
            throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Show {showId} is not public.");
        var show = aggregate.Shows.Single(s => s.Id == showId);
        if (aggregate.Mode != Domain.Enums.EventMode.Offline || aggregate.VenueId is null
            || show.Status == Domain.Enums.ShowStatus.Cancelled) return null;
        var map = await _repository.GetShowMapAsync(showId, ct);
        return map is not null && map.VenueId == aggregate.VenueId ? map : null;
    }
}
