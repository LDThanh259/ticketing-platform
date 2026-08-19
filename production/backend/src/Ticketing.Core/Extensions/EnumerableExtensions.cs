using Ticketing.Core.Models.Paging;

namespace Ticketing.Core.Extensions;

public static class EnumerableExtensions
{
    public static PagedResult<T> ToPagedResult<T>(this IEnumerable<T> source, int pageNumber, int pageSize)
    {
        var itemsList = source as IReadOnlyList<T> ?? source.ToList();
        var totalCount = itemsList.Count;
        var pagedItems = itemsList
            .Skip(Math.Max(0, (pageNumber - 1) * pageSize))
            .Take(pageSize)
            .ToList();

        return new PagedResult<T>(pagedItems, totalCount, pageNumber, pageSize);
    }
}
