using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;

namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// Bộ lọc dùng chung cho danh sách đơn (quản trị và ban tổ chức). Phạm vi (show nào được xem)
/// do caller áp trước; ở đây chỉ có các bộ lọc người dùng chọn.
/// </summary>
public static class OrderListQuery
{
    /// <summary>Từ khóa: mã đơn đầy đủ (GUID) hoặc một phần tên sự kiện.</summary>
    public static IQueryable<Order> ApplySearch(IQueryable<Order> query, string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return query;
        var text = q.Trim();
        return Guid.TryParse(text, out var orderId)
            ? query.Where(o => o.Id == orderId)
            : query.Where(o => o.EventName != null && o.EventName.Contains(text));
    }

    /// <summary>
    /// Lọc theo trạng thái HIỆU LỰC: đơn chờ thanh toán đã quá hạn là Expired dù cột status chưa đổi.
    /// Trả false khi giá trị không phải tên <see cref="OrderStatus"/>.
    /// </summary>
    public static bool TryApplyStatus(IQueryable<Order> query, string? status, DateTime now, out IQueryable<Order> result)
    {
        result = query;
        if (string.IsNullOrWhiteSpace(status)) return true;
        if (!Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) return false;
        result = parsed switch
        {
            OrderStatus.Expired => query.Where(o => o.Status == parsed || (o.Status == OrderStatus.PendingPayment && o.ExpiresAt <= now)),
            OrderStatus.PendingPayment => query.Where(o => o.Status == parsed && o.ExpiresAt > now),
            _ => query.Where(o => o.Status == parsed)
        };
        return true;
    }

    /// <summary>
    /// Số đơn theo trạng thái hiệu lực, khóa camelCase của <see cref="OrderStatus"/> cộng <c>all</c>.
    /// Gọi trên query đã lọc phạm vi + từ khóa nhưng CHƯA lọc status, để mỗi số khớp <c>total</c>
    /// khi chọn đúng tab đó và tổng các tab bằng <c>all</c>.
    /// </summary>
    public static async Task<Dictionary<string, int>> CountStatusFacetsAsync(
        IQueryable<Order> query, DateTime now, CancellationToken ct = default)
    {
        var groups = await query
            .GroupBy(o => new { o.Status, Lapsed = o.Status == OrderStatus.PendingPayment && o.ExpiresAt <= now })
            .Select(g => new { g.Key.Status, g.Key.Lapsed, Count = g.Count() })
            .ToListAsync(ct);
        var facets = Enum.GetValues<OrderStatus>().ToDictionary(Key, _ => 0);
        foreach (var group in groups)
            facets[Key(group.Lapsed ? OrderStatus.Expired : group.Status)] += group.Count;
        facets["all"] = groups.Sum(g => g.Count);
        return facets;
    }

    private static string Key(OrderStatus status) => JsonNamingPolicy.CamelCase.ConvertName(status.ToString());
}
