using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Contracts;
using Ticketing.Core.Models.Paging;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Infrastructure.Caching;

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
    private readonly ICacheStore? _cache;

    public PublicEventQueries(
        ICatalogRepository repository,
        IShowTrendingScoreReader? trendingScores = null,
        ICacheStore? cache = null)
    {
        _repository = repository;
        _trendingScores = trendingScores;
        _cache = cache;
    }

    /// <summary>
    /// Xếp hạng trending đổi chậm (theo doanh số vé) nhưng tính rất đắt: đọc id của mọi sự kiện
    /// khớp lọc + điểm của mọi show từ Booking. Cache riêng thứ hạng (chỉ danh sách id) để mọi
    /// trang và mọi khách dùng chung; dữ liệu từng trang (giá, trạng thái vé) vẫn nạp mới.
    /// </summary>
    internal static readonly TimeSpan TrendingRankingCacheDuration = TimeSpan.FromMinutes(2);

    /// <summary>Không đọc được điểm thì thứ hạng chỉ là thứ tự mặc định: giữ ngắn để sớm có điểm thật.</summary>
    internal static readonly TimeSpan UnscoredTrendingRankingCacheDuration = TimeSpan.FromSeconds(20);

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
        var ranking = _cache is null
            ? await RankTrendingAsync(normalized, ct)
            : await _cache.GetOrCreateAsync(
                TrendingRankingCacheKey(normalized),
                async token =>
                {
                    var computed = await RankTrendingAsync(normalized, token);
                    return (computed, new CacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = computed.Scored
                            ? TrendingRankingCacheDuration
                            : UnscoredTrendingRankingCacheDuration,
                    });
                },
                ct);

        var pageIds = ranking.EventIds
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArray();
        var items = await _repository.GetPublicEventDtosByIdsAsync(pageIds, ct);
        return new PagedResult<PublicEventDto>(
            items.ToList(),
            ranking.EventIds.Count,
            page,
            pageSize);
    }

    /// <summary>Thứ hạng trending của toàn bộ tập đã lọc (chỉ id), kèm cờ đã có điểm thật hay chưa.</summary>
    private async Task<TrendingRanking> RankTrendingAsync(PublicEventFilter normalized, CancellationToken ct)
    {
        // Chỉ nạp id (sự kiện + show) của tập đã khớp — không nạp aggregate của mọi sự kiện —
        // rồi mới nạp đầy đủ đúng trang cần trả về.
        var asOf = DateTime.UtcNow;
        var refs = await _repository.ListPublicEventShowRefsAsync(normalized, ct);
        var scored = true;
        IReadOnlyDictionary<Guid, double> scores;
        try
        {
            var showIds = refs
                .SelectMany(e => e.ShowIds)
                .Distinct()
                .ToArray();
            scores = showIds.Length == 0
                ? new Dictionary<Guid, double>()
                : await _trendingScores!.GetScoresAsync(showIds, asOf, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            scores = new Dictionary<Guid, double>();
            scored = false;
        }

        var ranked = refs
            .Select((item, index) => new
            {
                item.EventId,
                Index = index,
                Score = item.ShowIds.Sum(id => scores.GetValueOrDefault(id)),
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Index)
            .Select(x => x.EventId)
            .ToList();
        return new TrendingRanking { EventIds = ranked, Scored = scored };
    }

    /// <summary>Khoá cache thứ hạng: theo bộ lọc, KHÔNG theo trang — mọi trang dùng chung một thứ hạng.</summary>
    internal static string TrendingRankingCacheKey(PublicEventFilter normalized)
        => string.Join('|',
            "catalog:trending-ranking:v1",
            normalized.Q?.Trim().ToLowerInvariant() ?? "-",
            string.Join(',', normalized.CategorySlugs.Order(StringComparer.Ordinal)),
            normalized.Featured ? "f" : "-",
            normalized.Uncategorized ? "u" : "-",
            normalized.Ongoing ? "o" : "-",
            normalized.From?.ToUniversalTime().ToString("O") ?? "-",
            normalized.To?.ToUniversalTime().ToString("O") ?? "-");

    /// <summary>Giá trị cache được (JSON round-trip qua Redis): chỉ danh sách id đã xếp hạng.</summary>
    public sealed class TrendingRanking
    {
        public List<Guid> EventIds { get; init; } = [];
        public bool Scored { get; init; }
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
