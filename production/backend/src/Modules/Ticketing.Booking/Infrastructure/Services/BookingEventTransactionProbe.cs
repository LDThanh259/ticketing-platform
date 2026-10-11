using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Booking.Infrastructure.Services;

/// <summary>
/// Trả lời "các show này đã có order chưa" cho Catalog — xem
/// <see cref="IEventTransactionProbe"/>.
///
/// <para>Đi đúng một chặng DB (EXISTS) trên chính bảng Booking, không cần gọi ngược
/// Catalog: Catalog truyền showId của event xuống.</para>
/// </summary>
public sealed class BookingEventTransactionProbe(BookingDbContext db) : IEventTransactionProbe
{
    public Task<bool> HasTransactionsAsync(
        IReadOnlyCollection<Guid> showIds,
        CancellationToken cancellationToken = default)
    {
        if (showIds.Count == 0)
        {
            // Sự kiện chưa có show nào thì không thể có order. Trả về Task đã hoàn
            // tất để không tốn một vòng query cho câu trả lời đã biết trước.
            return Task.FromResult(false);
        }

        var ids = showIds.Distinct().ToArray();
        return db.Orders
            .AsNoTracking()
            .AnyAsync(order => db.Holds.Any(hold => hold.Id == order.HoldId && ids.Contains(hold.ShowId)),
                cancellationToken);
    }
}
