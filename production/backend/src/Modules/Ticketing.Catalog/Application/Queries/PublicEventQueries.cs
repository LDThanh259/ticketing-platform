using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Models.Paging;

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
}
