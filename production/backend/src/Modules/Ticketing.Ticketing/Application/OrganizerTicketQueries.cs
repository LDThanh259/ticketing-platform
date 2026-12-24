using Microsoft.EntityFrameworkCore;
using Ticketing.Core.Models.Paging;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// Read-side phục vụ Ban tổ chức. <b>Chỉ đọc bảng <c>tickets</c> của Ticketing</b> — không JOIN
/// sang Booking/Admission/Catalog.
///
/// <para><b>Vì sao <c>tickets</c> là nguồn chuẩn cho "người tham dự" và "vé đã bán".</b> Một dòng
/// vé chỉ được tạo bởi <see cref="PaymentConfirmedConsumer"/> sau khi Payment xác minh tiền về,
/// nên nó tự động loại: hold (<c>holds</c>), order <c>PendingPayment</c>/<c>Expired</c>/
/// <c>Cancelled</c> (chưa có vé), và mọi thứ suy ra từ capacity ở Catalog. Suy ra số vé từ
/// capacity là đoán, còn đây là dữ liệu đã phát hành.</para>
///
/// <para><b>Scope.</b> Module không biết organizer/organization; caller đã xác minh sở hữu ở
/// Catalog rồi truyền xuống tập <c>showIds</c>.</para>
/// </summary>
public sealed class OrganizerTicketQueries(TicketingDbContext db)
{
    public const int MaxPageSize = 100;

    /// <summary>
    /// Một vé. Không mang email/tên: vé không chứa PII, và dịch sang buyer là việc của Booking
    /// (vé chỉ giữ <c>OrderItemId</c>).
    /// </summary>
    public sealed record Row(
        Guid TicketId,
        Guid OrderItemId,
        Guid ShowId,
        Guid ActorId,
        TicketStatus Status,
        string? RevokeReason,
        string? SeatLabel,
        DateTime CreatedAt);

    /// <summary>
    /// Vé còn hiệu lực + vé đã thu hồi. <c>IssuedCount</c> là "vé bán": mọi vé từng phát hành và
    /// chưa bị thu hồi. Vé bị thu hồi do hoàn tiền vẫn từng bán nên tách riêng, không gộp vào
    /// <c>IssuedCount</c> và cũng không xoá khỏi lịch sử.
    /// </summary>
    public sealed record Totals(int IssuedCount, int RevokedCount, IReadOnlyList<ShowTotal> ByShow);

    public sealed record ShowTotal(Guid ShowId, int IssuedCount, int RevokedCount);

    private IQueryable<Ticket> Scoped(IReadOnlyCollection<Guid> showIds)
        => db.Tickets.AsNoTracking().Where(t => showIds.Contains(t.ShowId));

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>
    /// Trang vé của một sự kiện. Sắp xếp ổn định (CreatedAt giảm dần rồi Id) để chuyển trang
    /// không lặp lại dòng đã thấy.
    /// </summary>
    public async Task<PagedResult<Row>> ListAsync(
        IReadOnlyCollection<Guid> showIds,
        Guid? showId,
        TicketStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default,
        string? q = null)
    {
        var empty = PagedResult<Row>.Empty(Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
        if (showIds.Count == 0) return empty;

        var effectivePage = Math.Max(1, page);
        var effectiveSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = Scoped(showIds);
        if (showId is { } requested)
        {
            // showId ngoài showIds phải trả trang RỖNG, không phải bỏ luôn điều kiện lọc — bỏ
            // thì client đổi showId của sự kiện khác sẽ nhận lại TOÀN BỘ vé của sự kiện này.
            if (!showIds.Contains(requested)) return empty;
            query = query.Where(t => t.ShowId == requested);
        }
        if (status is { } requestedStatus) query = query.Where(t => t.Status == requestedStatus);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim();
            if (Guid.TryParse(needle, out var ticketId)) query = query.Where(t => t.Id == ticketId);
            else
            {
                needle = needle.ToLowerInvariant();
                query = query.Where(t => t.SeatLabel != null && t.SeatLabel.ToLower().Contains(needle));
            }
        }

        var ordered = query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id);
        var totalCount = await ordered.LongCountAsync(ct);

        var rows = await ordered
            .Skip((effectivePage - 1) * effectiveSize)
            .Take(effectiveSize)
            .Select(t => new Row(
                t.Id,
                t.OrderItemId,
                t.ShowId,
                t.ActorId,
                t.Status,
                t.RevokeReason,
                t.SeatLabel,
                t.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<Row>(
            [.. rows.Select(r => r with { CreatedAt = Utc(r.CreatedAt) })],
            totalCount,
            effectivePage,
            effectiveSize);
    }

    /// <summary>
    /// Vé của MỘT suất cho màn check-in thủ công: khớp tiền tố mã vé (≥ 6 ký tự hex, có hoặc
    /// không có <c>#</c>), một phần nhãn ghế, hoặc thuộc <paramref name="orderItemIds"/> mà
    /// Booking đã tìm theo người mua. Gồm cả vé đã thu hồi để BTC thấy vì sao không check-in được.
    /// </summary>
    public async Task<IReadOnlyList<Row>> SearchShowTicketsAsync(
        Guid showId, string needle, IReadOnlyCollection<Guid> orderItemIds, int limit,
        CancellationToken ct = default)
    {
        var lower = needle.Trim().ToLowerInvariant();
        if (lower.Length == 0) return [];
        var hexPrefix = lower.TrimStart('#');
        var isCodePrefix = hexPrefix.Length >= 6 && hexPrefix.Length <= 36 &&
                           hexPrefix.All(c => Uri.IsHexDigit(c) || c == '-');
        var items = orderItemIds.Count == 0 ? [] : orderItemIds.ToArray();

        var rows = await db.Tickets.AsNoTracking()
            .Where(t => t.ShowId == showId)
            .Where(t =>
                (isCodePrefix && t.Id.ToString().StartsWith(hexPrefix)) ||
                (t.SeatLabel != null && t.SeatLabel.ToLower().Contains(lower)) ||
                items.Contains(t.OrderItemId))
            .OrderBy(t => t.SeatLabel)
            .ThenBy(t => t.Id)
            .Take(Math.Clamp(limit, 1, MaxPageSize))
            .Select(t => new Row(
                t.Id,
                t.OrderItemId,
                t.ShowId,
                t.ActorId,
                t.Status,
                t.RevokeReason,
                t.SeatLabel,
                t.CreatedAt))
            .ToListAsync(ct);

        return [.. rows.Select(r => r with { CreatedAt = Utc(r.CreatedAt) })];
    }

    /// <summary>Tổng vé theo show + cả sự kiện. Đếm ở DB, không tải vé về.</summary>
    public async Task<Totals> GetTotalsAsync(
        IReadOnlyCollection<Guid> showIds, CancellationToken ct = default)
    {
        if (showIds.Count == 0) return new Totals(0, 0, []);

        var scoped = Scoped(showIds);
        var issued = await scoped.CountAsync(t => t.Status == TicketStatus.Issued, ct);
        var revoked = await scoped.CountAsync(t => t.Status == TicketStatus.Revoked, ct);

        // Gộp ở SQL, sắp xếp ở memory: một dòng cho mỗi suất, còn `OrderBy` đặt sau
        // `Select` vào một positional record thì không provider nào dịch nổi.
        var rows = await scoped
            .GroupBy(t => t.ShowId)
            .Select(g => new ShowTotal(
                g.Key,
                g.Count(t => t.Status == TicketStatus.Issued),
                g.Count(t => t.Status == TicketStatus.Revoked)))
            .ToListAsync(ct);

        return new Totals(issued, revoked, [.. rows.OrderByDescending(s => s.ShowId)]);
    }
}
