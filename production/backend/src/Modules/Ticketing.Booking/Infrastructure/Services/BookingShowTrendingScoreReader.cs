using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Booking.Infrastructure.Services;

/// <summary>
/// Tính điểm xu hướng cho Catalog — xem <see cref="IShowTrendingScoreReader"/>.
///
/// <para><b>Công thức.</b> Với mỗi đơn đã trả tiền (<c>Paid</c>, <c>RefundPending</c>,
/// <c>Refunded</c> — đúng tập "đã từng thu tiền" mà báo cáo Booking dùng),
/// điểm cộng thêm bằng số vé trong đơn nhân với trọng số suy giảm theo tuổi đơn:</para>
///
/// <code>score += quantity * 2 ^ (-ageDays)</code>
///
/// <para>Tuổi đơn tính từ <c>PaidAt</c> tới mốc <paramref name="asOfUtc"/> của caller,
/// nên vé vừa bán có trọng số 1, vé bán cách đây 1 ngày là 0,5, 7 ngày là 1/128.
/// Tổng điểm của một show là tổng trên mọi đơn hợp lệ của show đó tại mốc đã cho.</para>
///
/// <para>Chỉ đọc bảng của Booking (<c>orders</c>, <c>holds</c>, <c>order_items</c>);
/// việc gộp theo show thực hiện ở SQL bằng đúng phép JOIN tường minh mà
/// <c>OrganizerOrderQueries</c> dùng.</para>
/// </summary>
public sealed class BookingShowTrendingScoreReader(BookingDbContext db) : IShowTrendingScoreReader
{
    private static readonly OrderStatus[] EverPaidStatuses =
    [
        OrderStatus.Paid,
        OrderStatus.RefundPending,
        OrderStatus.Refunded,
    ];

    public async Task<IReadOnlyDictionary<Guid, double>> GetScoresAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default)
    {
        if (showIds.Count == 0)
        {
            return new Dictionary<Guid, double>();
        }

        var ids = showIds.Distinct().ToArray();
        var asOf = asOfUtc.Kind == DateTimeKind.Utc
            ? asOfUtc
            : DateTime.SpecifyKind(asOfUtc, DateTimeKind.Utc);

        // Gom theo (show, ngày bán) ở SQL rồi mới áp hàm suy giảm ở memory: phép
        // lũy thừa theo từng đơn không dịch được sang SQL một cách di động, còn số
        // dòng (show × ngày) luôn nhỏ so với số đơn.
        var rows = await db.Orders
            .AsNoTracking()
            .Where(o => EverPaidStatuses.Contains(o.Status)
                && o.PaidAt != null && o.PaidAt <= asOf
                && o.Hold != null && ids.Contains(o.Hold.ShowId))
            .Join(db.OrderItems.AsNoTracking(), o => o.Id, i => i.OrderId,
                (o, i) => new { o.Hold!.ShowId, PaidAt = o.PaidAt!.Value, i.Quantity })
            .GroupBy(x => new { x.ShowId, PaidDate = x.PaidAt.Date })
            .Select(g => new { g.Key.ShowId, g.Key.PaidDate, Tickets = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        var scores = new Dictionary<Guid, double>();
        foreach (var row in rows)
        {
            var ageDays = Math.Max(0d, (asOf.Date - row.PaidDate.Date).TotalDays);
            var weight = Math.Pow(2d, -ageDays);
            scores[row.ShowId] = scores.GetValueOrDefault(row.ShowId) + row.Tickets * weight;
        }

        return scores;
    }
}
