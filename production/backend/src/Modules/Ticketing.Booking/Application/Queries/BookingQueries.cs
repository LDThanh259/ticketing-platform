using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Api;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;

namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// Read-side của public Booking API.
///
/// Ba invariant áp dụng cho MỌI truy vấn ở đây:
///   1. Owner scope nằm TRONG điều kiện SQL, không lọc sau khi đã đọc — không bao giờ
///      tải tài nguyên của actor khác rồi mới quyết định ẩn/hiện.
///   2. "không tồn tại" và "thuộc actor khác" trả CÙNG một kết quả null ⇒ cùng 404,
///      cùng body ⇒ không rò ra sự tồn tại của tài nguyên.
///   3. Chỉ SELECT đúng các field được phép trả; buyer PII tồn tại trên Order nhưng không
///      được đưa vào OrderView; contact chỉ có trong checkout/receipt owner-scoped.
/// </summary>
public sealed class BookingQueries(BookingDbContext db)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<HoldResponse?> GetHoldAsync(Guid holdId, Guid actorId, CancellationToken ct)
    {
        var hold = await db.Holds
            .AsNoTracking()
            .Include(h => h.Items)
            .FirstOrDefaultAsync(h => h.Id == holdId && h.ActorId == actorId, ct);
        if (hold is null)
        {
            return null;
        }

        // serverTime đọc từ DB (SELECT NOW()) để effectiveStatus khớp đúng mốc mà
        // CreateHold/CancelHold/CreateOrder dùng — nếu lấy đồng hồ của app server thì
        // lệch vài giây đủ để FE tưởng còn hạn trong khi server đã từ chối checkout.
        var serverTime = await ReadDbNowAsync(ct);

        return new HoldResponse(
            hold.Id,
            hold.ShowId,
            hold.Status.ToString(),
            EffectiveStatus(hold, serverTime).ToString(),
            Utc(hold.ExpiresAt),
            serverTime,
            hold.Items
                .OrderBy(i => i.Id)
                .Select(i => new HoldItemView(i.InventoryUnitId, i.BucketId, i.Quantity))
                .ToList());
    }

    public async Task<OrderView?> GetOrderAsync(Guid orderId, Guid actorId, CancellationToken ct)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Include(o => o.Hold)
            .Include(o => o.Items).ThenInclude(i => i.SeatAllocations)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.ActorId == actorId, ct);
        return order is null ? null : ToView(order, await ReadDbNowAsync(ct));
    }

    public Task<OrderReceiptView?> GetPaidOrderReceiptAsync(Guid orderId, Guid actorId, CancellationToken ct) =>
        db.Orders.AsNoTracking()
            .Where(order => order.Id == orderId && order.ActorId == actorId && order.Status == OrderStatus.Paid)
            .Select(order => new OrderReceiptView(order.BuyerFullName, order.BuyerEmail, order.BuyerPhone))
            .SingleOrDefaultAsync(ct);

    // Only the dedicated owner checkout endpoint exposes this contact snapshot, never order/list projections.
    public Task<OrderReceiptView?> GetOrderCheckoutAsync(Guid orderId, Guid actorId, CancellationToken ct) =>
        db.Orders.AsNoTracking()
            .Where(order => order.Id == orderId && order.ActorId == actorId)
            .Select(order => new OrderReceiptView(order.BuyerFullName, order.BuyerEmail, order.BuyerPhone))
            .SingleOrDefaultAsync(ct);

    /// <summary>
    /// Lịch sử đơn của actor. Owner scope lọc TRƯỚC rồi mới đếm và phân trang — totalCount
    /// chỉ đếm trong scope của actor, không bao giờ lộ tổng số đơn của hệ thống.
    /// Sort ổn định: CreatedAt giảm dần, tie-break bằng Id giảm dần (Id là PK nên unique).
    /// </summary>
    public async Task<OrderPageResponse> ListOrdersAsync(
        Guid actorId, int? page, int? pageSize, CancellationToken ct)
    {
        var effectivePage = page is null or < 1 ? 1 : page.Value;
        var requestedSize = pageSize ?? 0;
        var effectivePageSize = requestedSize <= 0
            ? DefaultPageSize
            : Math.Clamp(requestedSize, 1, MaxPageSize);

        var scoped = db.Orders.AsNoTracking().Where(o => o.ActorId == actorId);
        var totalCount = await scoped.LongCountAsync(ct);

        // Offset tính bằng long: (page-1)*pageSize với page=int.MaxValue và pageSize=100
        // tràn int, tạo offset âm và PostgreSQL trả lỗi 500. Ngoài ra page vượt quá
        // trang cuối thì không có dòng nào để lấy — bỏ qua query cho nhẹ.
        var offset = (long)(effectivePage - 1) * effectivePageSize;

        List<OrderRow> rows = [];
        if (offset < totalCount)
        {
            rows = await scoped
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.Id)
                .Skip((int)Math.Min(offset, int.MaxValue))
                .Take(effectivePageSize)
                .Select(o => new OrderRow(
                    o.Id,
                    o.HoldId,
                    o.Status,
                    o.AmountMinor,
                    o.Currency,
                    o.ExpiresAt,
                    o.CreatedAt,
                    o.PaidAt,
                    o.TicketSubtotalMinor,
                    o.PlatformFeeMinor,
                    o.VatOnFeeMinor,
                    o.BuyerTotalMinor,
                    o.FeeBearer,
                    o.FeePolicyId,
                    o.FeePolicyVersion,
                    o.EventId,
                    o.ShowId ?? (o.Hold == null ? (Guid?)null : o.Hold.ShowId),
                    o.ShowEndAt,
                    o.EventName,
                    o.ShowStartAt,
                    o.VenueName,
                    o.VenueAddress,
                    o.Items
                        .OrderBy(i => i.TicketTypeId)
                        .Select(i => new OrderItemRow(i.TicketTypeId, i.Quantity, i.UnitPriceMinor, i.TicketTypeName, i.Id,
                            i.SeatAllocations.OrderBy(seat => seat.TicketOrdinal)
                                .Select(seat => new OrderSeatView(seat.TicketOrdinal, seat.InventoryUnitId, seat.SeatLabel, seat.SectionId)).ToList()))
                        .ToList()))
                .ToListAsync(ct);
        }

        var dbNow = await ReadDbNowAsync(ct);
        return new OrderPageResponse(
            rows.Select(row => ToView(row, dbNow)).ToList(),
            totalCount,
            effectivePage,
            effectivePageSize);
    }

    /// <summary>
    /// Trạng thái hiệu lực: deadline đã qua thì Expired bất kể row còn ghi Active
    /// (worker sweep chưa chạy). Đọc hold KHÔNG gia hạn hold.
    /// </summary>
    public static HoldStatus EffectiveStatus(Hold hold, DateTime dbNow) =>
        hold.Status == HoldStatus.Active && hold.ExpiresAt <= dbNow
            ? HoldStatus.Expired
            : hold.Status;

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static OrderView ToView(OrderRow row, DateTime dbNow) => new(
        row.OrderId,
        row.HoldId,
        OrderStatusRules.EffectiveStatus(row.Status, row.ExpiresAt, dbNow).ToString(),
        row.AmountMinor,
        row.Currency,
        Utc(row.ExpiresAt),
        Utc(row.CreatedAt),
        row.Items
            .Select(i => new OrderItemView(i.TicketTypeId, i.Quantity, i.UnitPriceMinor, i.TicketTypeName, i.OrderItemId, i.Seats))
            .ToList(),
        row.TicketSubtotalMinor,
        row.PlatformFeeMinor,
        row.VatOnFeeMinor,
        row.BuyerTotalMinor,
        row.FeeBearer,
        row.FeePolicyId,
        row.FeePolicyVersion,
        row.EventName,
        row.ShowStartAt is { } showStart ? Utc(showStart) : null,
        row.VenueName,
        row.VenueAddress,
        row.PaidAt is { } paidAt ? Utc(paidAt) : null,
        row.EventId, row.ShowId, row.ShowEndAt is { } endAt ? Utc(endAt) : null);

    private static OrderView ToView(Order order, DateTime dbNow) => new(
        order.Id,
        order.HoldId,
        OrderStatusRules.EffectiveStatus(order.Status, order.ExpiresAt, dbNow).ToString(),
        order.AmountMinor,
        order.Currency,
        Utc(order.ExpiresAt),
        Utc(order.CreatedAt),
        order.Items
            .OrderBy(i => i.TicketTypeId)
            .Select(i => new OrderItemView(i.TicketTypeId, i.Quantity, i.UnitPriceMinor, i.TicketTypeName, i.Id,
                i.SeatAllocations.OrderBy(seat => seat.TicketOrdinal)
                    .Select(seat => new OrderSeatView(seat.TicketOrdinal, seat.InventoryUnitId, seat.SeatLabel, seat.SectionId)).ToList()))
            .ToList(),
        order.TicketSubtotalMinor,
        order.PlatformFeeMinor,
        order.VatOnFeeMinor,
        order.BuyerTotalMinor,
        order.FeeBearer.ToString(),
        order.FeePolicyId,
        order.FeePolicyVersion,
        order.EventName,
        order.ShowStartAt is { } showStart ? Utc(showStart) : null,
        order.VenueName,
        order.VenueAddress,
        order.PaidAt is { } paidAt ? Utc(paidAt) : null,
        order.EventId, order.ShowId ?? order.Hold?.ShowId, order.ShowEndAt is { } endAt ? Utc(endAt) : null);

    private async Task<DateTime> ReadDbNowAsync(CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            // SqlQuery chỉ nhận FormattableString; không có tham số để nội suy nên
            // dùng SqlQueryRaw với hằng string.
            const string sql = "SELECT CURRENT_TIMESTAMP AS \"Value\"";
            var now = await db.Database.SqlQueryRaw<DateTime>(sql).ToListAsync(ct);
            if (now.Count > 0)
            {
                return DateTime.SpecifyKind(now[0], DateTimeKind.Utc);
            }
        }

        return DateTime.UtcNow;
    }

    // Projection trung gian: enum Status chuyển sang string ở memory (EF không dịch
    // được ToString() trên property có value converter), tránh kéo cả entity về.
    private sealed record OrderRow(
        Guid OrderId,
        Guid HoldId,
        OrderStatus Status,
        long AmountMinor,
        string Currency,
        DateTime ExpiresAt,
        DateTime CreatedAt,
        DateTime? PaidAt,
        long TicketSubtotalMinor,
        long PlatformFeeMinor,
        long VatOnFeeMinor,
        long BuyerTotalMinor,
        string FeeBearer,
        Guid FeePolicyId,
        int FeePolicyVersion,
        Guid? EventId,
        Guid? ShowId,
        DateTime? ShowEndAt,
        string? EventName,
        DateTime? ShowStartAt,
        string? VenueName,
        string? VenueAddress,
        List<OrderItemRow> Items);

    private sealed record OrderItemRow(Guid TicketTypeId, int Quantity, long UnitPriceMinor, string? TicketTypeName, Guid OrderItemId, List<OrderSeatView> Seats);
}
