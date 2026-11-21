using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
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

    public PublicEventQueries(ICatalogRepository repository) => _repository = repository;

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
        return await _repository.SearchPublicEventsAsync(
            filter with
            {
                CategorySlugs = filter.Uncategorized ? [] : categorySlugs,
                Sort = sort,
                Page = page,
                PageSize = pageSize
            }, ct);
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

    /// <summary>Resolve a show's assigned snapshot only when its event is public.</summary>
    public async Task<VenueMapDto?> GetPublicShowMapAsync(
        Guid showId, IMapVersionReader mapVersions, CancellationToken ct = default)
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
            || show.Status == Domain.Enums.ShowStatus.Cancelled
            || show.MapVersionId is not { } versionId)
        {
            return null;
        }

        var map = await mapVersions.GetMapAsync(versionId, ct);
        return map is not null && map.VenueId == eventAggregate.VenueId ? map : null;
    }

    /// <summary>
    /// Resolve the mutable live map only for a public offline, non-cancelled show with
    /// <c>MapVersionId == null</c> (legacy/unassigned compatibility; no age cutoff).
    /// </summary>
    public async Task<VenueMapDto?> GetPublicLegacyShowMapAsync(
        Guid showId, ILegacyShowMapReader venueMaps, CancellationToken ct = default)
    {
        var eventAggregate = await _repository.GetEventByShowIdAsync(showId, ct);
        if (eventAggregate is null || !eventAggregate.Status.IsPubliclyVisible())
        {
            return null;
        }

        var show = eventAggregate.Shows.FirstOrDefault(candidate => candidate.Id == showId);
        if (show is null)
        {
            return null;
        }
        if (eventAggregate.Mode != Domain.Enums.EventMode.Offline
            || eventAggregate.VenueId is not { } venueId
            || show.Status == Domain.Enums.ShowStatus.Cancelled
            || show.MapVersionId is not null)
        {
            return null;
        }

        return await venueMaps.GetPublicLegacyShowMapAsync(showId, venueId, ct);
    }
}
