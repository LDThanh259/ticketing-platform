using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Models.Paging;

namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// Read-side phục vụ Ban tổ chức. <b>Chỉ đọc bảng của Booking</b> (<c>holds</c>, <c>orders</c>,
/// <c>order_items</c>) — không JOIN sang Payment/Ticketing/Admission.
///
/// <para><b>Scope quyền không nằm ở đây.</b> Module này không biết ai là organizer và không
/// biết event nào thuộc tổ chức nào: caller đã kiểm tra sở hữu ở module Catalog rồi truyền
/// xuống đúng tập <c>showIds</c>. Show id là capability: không có nó thì không có dữ liệu.</para>
///
/// <para><b>Ý nghĩa trạng thái</b> (xem <see cref="OrderStatus"/>): <c>Paid</c>, <c>RefundPending</c> và <c>Refunded</c>
/// đều là đơn đã từng thu tiền, dùng cho gross và báo cáo vé.
/// tính là đã bán. <c>PendingPayment</c>/<c>Expired</c> là giỏ chưa thành
/// tiền — không phải vé. <c>LateSuccessRefundPending</c> là tiền ĐÃ thu nhưng còn nợ hoàn;
/// nó không vào gross (đơn không ở trạng thái Paid) và không vào net.</para>
/// </summary>
public sealed class OrganizerOrderQueries(BookingDbContext db)
{
    public const int MaxPageSize = 100;

    /// <summary>Một dòng đơn hàng trả về cho Ban tổ chức.</summary>
    public sealed record Row(
        Guid OrderId,
        Guid ShowId,
        OrderStatus Status,
        long AmountMinor,
        long TicketSubtotalMinor,
        long PlatformFeeMinor,
        long PlatformFeeRefundedMinor,
        long VatOnFeeMinor,
        long BuyerTotalMinor,
        long? OrganizerPayableMinor,
        PayoutStatus? PayoutStatus,
        string? PayoutReference,
        Guid? PayoutConfirmedBy,
        string Currency,
        DateTime CreatedAt,
        DateTime? PaidAt,
        string? BuyerEmail,
        int TicketQuantity);

    /// <summary>Tổng hợp theo show + tổng cả sự kiện. Chỉ gồm đơn <c>Paid</c>.</summary>
    public sealed record Totals(
        int PaidOrderCount,
        long GrossAmountMinor,
        string Currency,
        IReadOnlyList<ShowTotal> ByShow);

    public sealed record ShowTotal(Guid ShowId, int PaidOrderCount, long GrossAmountMinor);

    /// <summary>Buyer tối thiểu cho một trang vé (Ticket.OrderItemId → Order).</summary>
    public sealed record Buyer(Guid OrderItemId, Guid OrderId, Guid ShowId, Guid ActorId, string? BuyerEmail);

    /// <summary>
    /// Vé bán theo hạng vé. Nguồn là <c>order_items</c> của đơn <c>Paid</c> trong khoảng — cùng
    /// nguồn với gross revenue để "tiền" và "số vé" luôn khớp nhau (một đơn đã trả tiền là một
    /// lần phát hành vé). Vé chưa phát hành (giữ chỗ, đơn chờ/hết hạn) không có mặt ở đây.
    /// </summary>
    public sealed record TicketTypeTotal(Guid ShowId, Guid TicketTypeId, int TicketQuantity, long RevenueMinor);

    /// <summary>One UTC-day bucket. Orders and ticket quantity use the same paid-order scope.</summary>
    public sealed record SalesDay(DateTime DateUtc, int PaidOrders, int TicketsSold, long GrossRevenueMinor);

    /// <summary>Minimal recent order row for the organizer dashboard; never contains the order ID.</summary>
    public sealed record RecentRow(
        Guid OrderId,
        Guid ShowId,
        OrderStatus Status,
        long AmountMinor,
        string Currency,
        DateTime CreatedAt,
        DateTime? PaidAt,
        DateTime? ShowStartAt,
        string? BuyerEmail,
        int TicketQuantity);

    /// <summary>Đơn đã trả tiền trong khoảng thời gian — nguồn cho báo cáo hoàn tiền của Payment.</summary>
    public sealed record PaidOrderRef(
        Guid OrderId, Guid ShowId, long AmountMinor, string Currency, DateTime PaidAt,
        long TicketSubtotalMinor, long PlatformFeeMinor, long PlatformFeeRefundedMinor,
        long? OrganizerPayableMinor, PayoutStatus? PayoutStatus, string? PayoutReference, Guid? PayoutConfirmedBy);

    private IQueryable<Order> Scoped(IReadOnlyCollection<Guid> showIds)
        => db.Orders.AsNoTracking()
            .Where(o => o.Hold != null && showIds.Contains(o.Hold.ShowId));

    /// <param name="fromUtc">Bắt đầu khoảng, UTC, bao gồm.</param>
    /// <param name="toUtcExclusive">Kết thúc khoảng, UTC, KHÔNG bao gồm.</param>
    private static IQueryable<Order> InWindow(IQueryable<Order> query, DateTime? fromUtc, DateTime? toUtcExclusive)
    {
        if (fromUtc is { } from) query = query.Where(o => o.PaidAt != null && o.PaidAt >= from);
        if (toUtcExclusive is { } to) query = query.Where(o => o.PaidAt != null && o.PaidAt < to);
        return query;
    }

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private async Task<DateTime> ReadDbNowAsync(CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            var now = await db.Database.SqlQueryRaw<DateTime>(
                "SELECT CURRENT_TIMESTAMP AS \"Value\"").ToListAsync(ct);
            if (now.Count > 0) return DateTime.SpecifyKind(now[0], DateTimeKind.Utc);
        }

        return DateTime.UtcNow;
    }

    /// <summary>
    /// Danh sách đơn của một sự kiện, phân trang tại DB. <paramref name="includeBuyerEmail"/>
    /// do tầng API bật theo permission — mặc định KHÔNG trả PII.
    /// </summary>
    public async Task<PagedResult<Row>> ListAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        string? q,
        int page,
        int pageSize,
        bool includeBuyerEmail,
        CancellationToken ct = default)
    {
        var empty = PagedResult<Row>.Empty(Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
        if (showIds.Count == 0) return empty;

        var effectivePage = Math.Max(1, page);
        var effectiveSize = Math.Clamp(pageSize, 1, MaxPageSize);

        // `Include(o => o.Hold)` là bắt buộc: `showIds` đến từ `o.Hold.ShowId`, và đọc
        // `order.Hold!.ShowId` khi navigation chưa được nạp là NullReferenceException — một
        // lỗi 500 chỉ xuất hiện ở những truy vấn có điều kiện lọc khiến EF bỏ join.
        var query = (IQueryable<Order>)Scoped(showIds)
            .Include(o => o.Hold)
            .Include(o => o.Items);

        if (!string.IsNullOrWhiteSpace(q))
        {
            // Chỉ tìm trên email buyer: tên/điện thoại là PII không được lộ ra thêm qua
            // tìm kiếm mù (đoán ký tự để suy ra tên người khác).
            var needle = q.Trim().ToLowerInvariant();
            query = query.Where(o => o.BuyerEmail != null && o.BuyerEmail.ToLower().Contains(needle));
        }

        // Sắp xếp ổn định: PaidAt giảm dần rồi Id (PK) — không có tiebreaker thì trang N+1
        // lặp lại dòng đã thấy ở trang N.
        var ordered = query.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id);
        var totalCount = await ordered.LongCountAsync(ct);

        var rows = await ordered
            .Skip((effectivePage - 1) * effectiveSize)
            .Take(effectiveSize)
            .ToListAsync(ct);
        var dbNow = await ReadDbNowAsync(ct);

        return new PagedResult<Row>(
            [.. rows.Select(order => new Row(
                order.Id,
                order.Hold!.ShowId,
                OrderStatusRules.EffectiveStatus(order.Status, order.ExpiresAt, dbNow),
                order.AmountMinor,
                order.TicketSubtotalMinor,
                order.PlatformFeeMinor,
                order.PlatformFeeRefundedMinor,
                order.VatOnFeeMinor,
                order.BuyerTotalMinor,
                order.OrganizerPayableMinor,
                order.PayoutStatus,
                order.PayoutReference,
                order.PayoutConfirmedBy,
                order.Currency,
                Utc(order.CreatedAt),
                order.PaidAt is { } paidAt ? Utc(paidAt) : null,
                includeBuyerEmail ? order.BuyerEmail : null,
                order.Items.Sum(i => i.Quantity)))],
            totalCount,
            effectivePage,
            effectiveSize);
    }

    /// <summary>
    /// Tổng hợp doanh thu gộp: chỉ <c>Paid</c>, theo khoảng <c>PaidAt</c> đã lọc. Gross KHÔNG trừ
    /// hoàn tiền — phần hoàn nằm ở Payment và chỉ được trừ khi provider đã xác nhận.
    /// </summary>
    public async Task<Totals> GetTotalsAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        string? fallbackCurrency = null,
        CancellationToken ct = default)
    {
        // Khoảng không có đơn Paid thì không có dòng nào để đọc currency — nhưng báo cáo vẫn
        // phải hiển thị đúng đơn vị. Trả "VND" cứng ở đây là khiến một sự kiện dùng USD/USDK
        // hiện "0 VND". Vì vậy caller phải truyền currency của sự kiện xuống.
        var currency = string.IsNullOrWhiteSpace(fallbackCurrency) ? "VND" : fallbackCurrency;
        if (showIds.Count == 0) return new Totals(0, 0, currency, []);

        var paid = InWindow(Scoped(showIds), fromUtc, toUtcExclusive)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.Refunded);

        // Gộp ở SQL, sắp xếp ở memory: tối đa một dòng cho mỗi suất, còn `OrderBy` đặt sau
        // `Select` vào một positional record thì không provider nào dịch nổi.
        var byShow = (await paid
            .GroupBy(o => o.Hold!.ShowId)
            .Select(g => new ShowTotal(
                g.Key,
                g.Count(),
                g.Sum(o => o.AmountMinor)))
            .ToListAsync(ct))
            .OrderByDescending(s => s.ShowId)
            .ToList();

        // Một sự kiện chỉ có một currency (Catalog chốt), nên cộng dồn minor không cần quy đổi.
        // Nếu dữ liệu lệch với currency sự kiện thì dòng đầu tiên vẫn là dữ liệu thật.
        var actual = await paid.Select(o => o.Currency).FirstOrDefaultAsync(ct);

        return new Totals(
            byShow.Sum(s => s.PaidOrderCount),
            byShow.Sum(s => s.GrossAmountMinor),
            actual ?? currency,
            byShow);
    }

    /// <summary>
    /// Vé bán theo hạng vé, chỉ trong đơn <c>Paid</c> của khoảng đã lọc. Cùng nguồn với gross
    /// revenue nên "tiền" và "số vé" luôn khớp nhau.
    /// </summary>
    public async Task<IReadOnlyList<TicketTypeTotal>> GetTicketTypeTotalsAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        // JOIN tường minh với order_items thay vì đi qua navigation `o.Items`: duyệt collection
        // trong phép chiếu sẽ biến thành APPLY/lateral, chỉ provider mới hỗ trợ mới dịch được.
        var paid = InWindow(Scoped(showIds), fromUtc, toUtcExclusive)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.Refunded);

        var rows = await paid
            .Join(db.OrderItems.AsNoTracking(), o => o.Id, i => i.OrderId,
                (o, i) => new { o.Hold!.ShowId, i.TicketTypeId, i.Quantity, i.UnitPriceMinor })
            .GroupBy(x => new { x.ShowId, x.TicketTypeId })
            .Select(g => new TicketTypeTotal(
                g.Key.ShowId,
                g.Key.TicketTypeId,
                g.Sum(x => x.Quantity),
                g.Sum(x => (long)x.Quantity * x.UnitPriceMinor)))
            .ToListAsync(ct);

        return
        [
            .. rows.OrderByDescending(t => t.ShowId).ThenBy(t => t.TicketTypeId)
        ];
    }

    /// <summary>Daily paid orders, ticket quantities, and gross amount for the requested window.</summary>
    public async Task<IReadOnlyList<SalesDay>> GetSalesByDayAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        var paid = InWindow(Scoped(showIds), fromUtc, toUtcExclusive)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.Refunded);
        var totals = await paid
            .GroupBy(o => o.PaidAt!.Value.Date)
            .Select(g => new { DateUtc = g.Key, PaidOrders = g.Count(), GrossRevenueMinor = g.Sum(o => o.AmountMinor) })
            .ToListAsync(ct);
        var tickets = await paid
            .Join(db.OrderItems.AsNoTracking(), o => o.Id, i => i.OrderId,
                (o, i) => new { DateUtc = o.PaidAt!.Value.Date, i.Quantity })
            .GroupBy(x => x.DateUtc)
            .Select(g => new { DateUtc = g.Key, TicketsSold = g.Sum(x => x.Quantity) })
            .ToListAsync(ct);

        var ticketCounts = tickets.ToDictionary(x => x.DateUtc, x => x.TicketsSold);
        return totals.OrderBy(x => x.DateUtc)
            .Select(x => new SalesDay(
                Utc(x.DateUtc), x.PaidOrders, ticketCounts.GetValueOrDefault(x.DateUtc), x.GrossRevenueMinor))
            .ToArray();
    }

    /// <summary>
    /// Như <see cref="GetSalesByDayAsync"/> nhưng chia ngày theo lịch của <paramref name="timeZone"/>.
    /// SQL không có phép đổi múi giờ dùng chung cho Postgres và SQLite, nên chỉ lấy các cột cần
    /// (một dòng mỗi đơn trong khoảng của một sự kiện) rồi chia nhóm ở bộ nhớ. <c>DateUtc</c> của
    /// mỗi dòng là nửa đêm địa phương quy về UTC, để client định dạng lại bằng cùng múi giờ.
    /// </summary>
    public async Task<IReadOnlyList<SalesDay>> GetSalesByLocalDayAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        TimeZoneInfo timeZone,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        var paid = InWindow(Scoped(showIds), fromUtc, toUtcExclusive)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.Refunded);
        var orderRows = await paid
            .Select(o => new { o.Id, PaidAt = o.PaidAt!.Value, o.AmountMinor })
            .ToListAsync(ct);
        var quantities = await paid
            .Join(db.OrderItems.AsNoTracking(), o => o.Id, i => i.OrderId, (o, i) => new { o.Id, i.Quantity })
            .GroupBy(x => x.Id)
            .Select(g => new { OrderId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Quantity, ct);

        return orderRows
            .GroupBy(o => TimeZoneInfo.ConvertTimeFromUtc(Utc(o.PaidAt), timeZone).Date)
            .OrderBy(g => g.Key)
            .Select(g => new SalesDay(
                TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(g.Key, DateTimeKind.Unspecified), timeZone),
                g.Count(),
                g.Sum(o => quantities.GetValueOrDefault(o.Id)),
                g.Sum(o => o.AmountMinor)))
            .ToArray();
    }

    /// <summary>Latest event orders for the dashboard. Exposes buyer email only when explicitly requested.</summary>
    public async Task<IReadOnlyList<RecentRow>> ListRecentAsync(
        IReadOnlyCollection<Guid> showIds,
        int limit,
        bool includeBuyerEmail,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        var effectiveLimit = Math.Clamp(limit, 1, 10);
        var now = await ReadDbNowAsync(ct);
        var rows = await Scoped(showIds)
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Take(effectiveLimit)
            .Select(o => new
            {
                o.Id,
                o.Hold!.ShowId,
                o.Status,
                o.ExpiresAt,
                o.AmountMinor,
                o.Currency,
                o.CreatedAt,
                o.PaidAt,
                o.ShowStartAt,
                o.BuyerEmail,
                TicketQuantity = o.Items.Sum(i => i.Quantity)
            })
            .ToListAsync(ct);

        return rows.Select(o => new RecentRow(
            o.Id,
            o.ShowId,
            OrderStatusRules.EffectiveStatus(o.Status, o.ExpiresAt, now),
            o.AmountMinor,
            o.Currency,
            Utc(o.CreatedAt),
            o.PaidAt is { } paidAt ? Utc(paidAt) : null,
            o.ShowStartAt is { } showStartAt ? Utc(showStartAt) : null,
            includeBuyerEmail ? o.BuyerEmail : null,
            o.TicketQuantity)).ToArray();
    }

    /// <summary>
    /// Danh sách đơn đã trả tiền (id + show + số tiền) để Payment đối soát hoàn tiền theo đúng
    /// scope của sự kiện. Payment không biết show nên nó cần khóa ngoại này từ Booking.
    /// </summary>
    public async Task<IReadOnlyList<PaidOrderRef>> ListPaidOrdersAsync(
        IReadOnlyCollection<Guid> showIds,
        DateTime? fromUtc,
        DateTime? toUtcExclusive,
        CancellationToken ct = default)
    {
        if (showIds.Count == 0) return [];

        return await InWindow(Scoped(showIds), fromUtc, toUtcExclusive)
            .Where(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.RefundPending || o.Status == OrderStatus.Refunded)
            .OrderBy(o => o.Id)
            .Select(o => new PaidOrderRef(o.Id, o.Hold!.ShowId, o.AmountMinor, o.Currency, o.PaidAt!.Value,
                o.TicketSubtotalMinor, o.PlatformFeeMinor, o.PlatformFeeRefundedMinor,
                o.OrganizerPayableMinor, o.PayoutStatus, o.PayoutReference, o.PayoutConfirmedBy))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Buyer tối thiểu cho một trang vé. Vé giữ <c>OrderItemId</c>, không giữ OrderId/email, nên
    /// chỉ Booking mới dịch được id đó thành đơn. Không bao giờ trả tên/điện thoại.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, Buyer>> GetBuyersByOrderItemIdsAsync(
        IReadOnlyCollection<Guid> orderItemIds,
        bool includeBuyerEmail,
        CancellationToken ct = default)
    {
        if (orderItemIds.Count == 0) return new Dictionary<Guid, Buyer>();

        var rows = await db.OrderItems.AsNoTracking()
            .Where(i => orderItemIds.Contains(i.Id))
            .Select(i => new Buyer(
                i.Id,
                i.OrderId,
                i.Order!.Hold!.ShowId,
                i.Order.ActorId,
                includeBuyerEmail ? i.Order.BuyerEmail : null))
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.OrderItemId);
    }

    /// <summary>Người mua của một vé, dùng cho màn check-in thủ công (cần tên để nhận ra khách).</summary>
    public sealed record CheckInBuyer(
        Guid OrderItemId,
        Guid OrderId,
        string? TicketTypeName,
        string? BuyerFullName,
        string? BuyerEmail,
        string? BuyerPhone);

    /// <summary>
    /// Order item của một suất mà đơn khớp <paramref name="needle"/>: tiền tố mã đơn, email đúng
    /// (không phân biệt hoa thường), một phần tên, hoặc số điện thoại (so theo 9 chữ số cuối để
    /// <c>0901…</c> và <c>+84 901…</c> cùng khớp). Chỉ đơn đã có vé (đã thu tiền) mới có ý nghĩa,
    /// nhưng việc lọc vé thật là của Ticketing nên ở đây không lọc theo trạng thái.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> FindOrderItemIdsForCheckInAsync(
        Guid showId, string needle, int limit, CancellationToken ct = default)
    {
        var text = needle.Trim();
        if (text.Length == 0) return [];
        var lower = text.ToLowerInvariant();
        var hexPrefix = lower.TrimStart('#');
        var isCodePrefix = hexPrefix.Length >= 6 && hexPrefix.Length <= 36 &&
                           hexPrefix.All(c => Uri.IsHexDigit(c) || c == '-');
        var digits = new string(text.Where(char.IsDigit).ToArray());
        var phoneTail = digits.Length >= 6 && digits.Length >= text.Count(c => !char.IsWhiteSpace(c)) - 3
            ? digits[Math.Max(0, digits.Length - 9)..]
            : null;
        var isEmail = text.Contains('@');

        var orders = db.Orders.AsNoTracking().Where(o => o.Hold!.ShowId == showId);
        orders = orders.Where(o =>
            (isCodePrefix && o.Id.ToString().StartsWith(hexPrefix)) ||
            (isEmail && o.BuyerEmail != null && o.BuyerEmail.ToLower() == lower) ||
            (!isEmail && phoneTail == null && o.BuyerFullName != null && o.BuyerFullName.ToLower().Contains(lower)) ||
            (phoneTail != null && o.BuyerPhone != null &&
             o.BuyerPhone.Replace(" ", "").Replace("-", "").Replace(".", "").Contains(phoneTail)));

        return await db.OrderItems.AsNoTracking()
            .Where(i => orders.Select(o => o.Id).Contains(i.OrderId))
            .OrderBy(i => i.Id)
            .Select(i => i.Id)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct);
    }

    /// <summary>Tên, email, số điện thoại và hạng vé của các order item đã cho.</summary>
    public async Task<IReadOnlyDictionary<Guid, CheckInBuyer>> GetCheckInBuyersAsync(
        IReadOnlyCollection<Guid> orderItemIds, CancellationToken ct = default)
    {
        if (orderItemIds.Count == 0) return new Dictionary<Guid, CheckInBuyer>();

        var rows = await db.OrderItems.AsNoTracking()
            .Where(i => orderItemIds.Contains(i.Id))
            .Select(i => new CheckInBuyer(
                i.Id,
                i.OrderId,
                i.TicketTypeName,
                i.Order!.BuyerFullName,
                i.Order.BuyerEmail,
                i.Order.BuyerPhone))
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.OrderItemId);
    }
}
