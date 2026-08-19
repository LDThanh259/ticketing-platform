namespace Ticketing.Core.Models.Paging;

/// <summary>
/// Standard pagination request parameters.
/// </summary>
public record PagedRequest
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? SortBy { get; init; }
    public bool IsDescending { get; init; }

    public int Skip => Math.Max(0, (PageNumber - 1) * PageSize);
}

public record PageParams
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? SortBy { get; init; }
    public bool IsDescending { get; init; }

    public int Skip => Math.Max(0, (PageNumber - 1) * PageSize);
}
