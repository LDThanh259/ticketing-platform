using System.Text;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Một vé trả về cho chủ vé. Không chứa PII hay dữ liệu thanh toán.</summary>
/// <param name="SeatLabel">
/// Nhãn ghế của vé reserved, <c>null</c> với vé GA (D9). Trường này là phần ĐỌC của D9 — ghế
/// đã được chụp vào vé từ TICKETING-001/Prompt 3; việc đưa vào contract đọc là đề xuất của
/// agent (chủ vé cần thấy chỗ đã mua), không phải quyết định của owner.
/// </param>
public sealed record TicketView(
    Guid TicketId,
    Guid OrderId,
    Guid OrderItemId,
    int Ordinal,
    Guid ShowId,
    string Status,
    int TokenVersion,
    string? SeatLabel,
    Guid? SectionId,
    DateTime CreatedAt,
    string? EventName,
    DateTime? ShowStartAt,
    string? VenueName);

/// <summary>Trang vé của buyer: keyset pagination theo (CreatedAt desc, Id desc).</summary>
public sealed record TicketPageResponse(
    IReadOnlyList<TicketView> Items, string? NextCursor, bool HasMore);

/// <summary>
/// Read-side của <c>GET /api/v1/me/tickets</c>.
///
/// Ba invariant giống BookingQueries:
///   1. Owner scope nằm TRONG điều kiện SQL, không lọc sau khi đã đọc.
///   2. Cursor là id vé đã trả; tra cứu anchor cũng giới hạn theo actor nên không dùng để dò
///      xem vé của người khác có tồn tại hay không.
///   3. Chỉ SELECT đúng field được phép trả. Không có token/QR/thanh toán ở đây — QR ký là
///      TICKETING-002, chưa triển khai.
/// </summary>
public sealed class TicketQueries(TicketingDbContext db, BookingDbContext booking)
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    public async Task<TicketPageResponse> ListMyTicketsAsync(
        Guid actorId, int? limit, string? cursor, CancellationToken ct)
    {
        var effectiveLimit = limit is null or < 1 ? DefaultLimit : Math.Min(limit.Value, MaxLimit);

        Guid? cursorId = null;
        DateTime? cursorCreatedAt = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!TryDecodeCursor(cursor, out var ticketId, out var createdAt)) return Empty();
            var anchor = await db.Tickets.AsNoTracking()
                .Where(x => x.ActorId == actorId && x.Id == ticketId)
                .Select(x => (DateTime?)x.CreatedAt)
                .SingleOrDefaultAsync(ct);
            // Cursor không thuộc scope này (đã xoá, hoặc của người khác) → trang rỗng chứ không
            // phải 404: không rò ra sự tồn tại của vé nào đó.
            if (anchor is null) return Empty();
            cursorId = ticketId;
            cursorCreatedAt = anchor;
        }

        var page = await LoadPageAsync(actorId, effectiveLimit + 1, cursorId, cursorCreatedAt, ct);
        var hasMore = page.Count > effectiveLimit;
        if (hasMore) page.RemoveAt(page.Count - 1);
        if (page.Count == 0) return Empty();

        // `tickets` và `order_items` nằm ở HAI DbContext khác nhau nên EF không dịch được
        // cross-context join. Lấy orderId cho đúng các dòng của trang bằng MỘT truy vấn
        // `IN` — bounded theo pageSize, không N+1.
        var itemIds = page.Select(p => p.OrderItemId).ToArray();
        var orderIds = await booking.OrderItems.AsNoTracking()
            .Where(x => itemIds.Contains(x.Id))
            .Select(x => new { x.Id, x.OrderId })
            .ToDictionaryAsync(x => x.Id, x => x.OrderId, ct);

        var relatedOrderIds = orderIds.Values.Distinct().ToArray();
        var orderSnapshots = await booking.Orders.AsNoTracking()
            .Where(x => relatedOrderIds.Contains(x.Id))
            .Select(x => new { x.Id, x.EventName, x.ShowStartAt, x.VenueName })
            .ToDictionaryAsync(x => x.Id, ct);

        // Status.ToString() ở MEMORY: EF không dịch được ToString() trên property có
        // value converter (xem BookingQueries.OrderRow).
        var items = page.Select(x =>
        {
            var orderId = orderIds.GetValueOrDefault(x.OrderItemId);
            orderSnapshots.TryGetValue(orderId, out var order);
            return new TicketView(
                x.TicketId, orderId, x.OrderItemId, x.Ordinal, x.ShowId,
                x.Status.ToString(), x.TokenVersion, x.SeatLabel, x.SectionId, Utc(x.CreatedAt),
                x.EventName ?? order?.EventName,
                UtcNullable(x.ShowStartAt ?? order?.ShowStartAt),
                x.VenueName ?? order?.VenueName);
        }).ToList();
        var last = page[^1];

        return new TicketPageResponse(
            items, hasMore ? EncodeCursor(last.TicketId, last.CreatedAt) : null, hasMore);
    }

    private Task<List<TicketRow>> LoadPageAsync(
        Guid actorId, int take, Guid? cursorId, DateTime? cursorCreatedAt, CancellationToken ct)
    {
        var scoped = db.Tickets.AsNoTracking().Where(x => x.ActorId == actorId);
        if (cursorId is Guid id && cursorCreatedAt is DateTime created)
        {
            // Keyset: bỏ mọi dòng đứng trước (CreatedAt, Id) của vé đã trả. Id là PK nên
            // thứ tự phụ tie-break luôn ổn định, kể cả khi cả vé của một order cùng dbNow.
            scoped = scoped.Where(x =>
                x.CreatedAt < created || (x.CreatedAt == created && x.Id < id));
        }

        return scoped
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(take)
            .Select(x => new TicketRow(
                x.Id, x.OrderItemId, x.Ordinal, x.ShowId, x.Status, x.TokenVersion,
                x.SeatLabel, x.SectionId, x.CreatedAt, x.EventName, x.ShowStartAt, x.VenueName))
            .ToListAsync(ct);
    }

    private static TicketPageResponse Empty() => new([], null, false);

    private static string EncodeCursor(Guid ticketId, DateTime createdAt) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{createdAt:O}|{ticketId:N}"));

    private static bool TryDecodeCursor(string cursor, out Guid ticketId, out DateTime createdAt)
    {
        ticketId = Guid.Empty;
        createdAt = default;
        try
        {
            var raw = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var separator = raw.IndexOf('|', StringComparison.Ordinal);
            if (separator <= 0) return false;
            return DateTime.TryParse(
                       raw.AsSpan(0, separator),
                       System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.RoundtripKind,
                       out createdAt)
                   && Guid.TryParseExact(raw.AsSpan(separator + 1), "N", out ticketId);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? UtcNullable(DateTime? value) => value is { } date ? Utc(date) : null;

    private sealed record TicketRow(
        Guid TicketId, Guid OrderItemId, int Ordinal, Guid ShowId,
        TicketStatus Status, int TokenVersion, string? SeatLabel, Guid? SectionId, DateTime CreatedAt,
        string? EventName, DateTime? ShowStartAt, string? VenueName);
}
