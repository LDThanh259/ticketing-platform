using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Api;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Inventory.Application;

namespace Ticketing.Booking.Application.Queries;

/// <summary>
/// "Đơn đang chờ" của buyer: hold chưa thành đơn (còn bước Thông tin) và đơn chờ thanh toán
/// (còn bước Thanh toán), kèm các lượt vừa hết hạn trong <see cref="ExpiredWindow"/> để buyer thấy
/// rõ vì sao không tiếp tục được.
///
/// Owner scope nằm trong điều kiện SQL như mọi query của Booking. Không trả buyer PII.
/// Hold được buyer tự hủy (kể cả hủy đơn chờ thanh toán) không còn là "đang chờ" nên bị loại.
/// Hiển thị hold chỉ là đọc: không gia hạn TTL, không định giá lại theo phí — tổng của hold là
/// tiền vé tạm tính, phí do bước checkout báo giá.
/// </summary>
public sealed class PendingCheckoutQueries(
    BookingDbContext db,
    ICatalogTicketTypeReader catalogReader,
    IInventoryItemMetadataReader inventoryMetadata)
{
    public static readonly TimeSpan ExpiredWindow = TimeSpan.FromHours(24);
    public const int MaxItems = 20;

    public async Task<PendingCheckoutListResponse> ListAsync(Guid actorId, CancellationToken ct)
    {
        var now = await ReadDbNowAsync(ct);
        var since = now - ExpiredWindow;

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.ActorId == actorId
                && (o.Status == OrderStatus.PendingPayment || o.Status == OrderStatus.Expired)
                && o.ExpiresAt > since
                && (o.Hold == null || o.Hold.Status != HoldStatus.Cancelled))
            .OrderByDescending(o => o.ExpiresAt).ThenByDescending(o => o.Id)
            .Take(MaxItems)
            .Select(o => new
            {
                o.Id, o.HoldId, o.Status, o.ExpiresAt, o.CreatedAt, o.EventId,
                ShowId = o.ShowId ?? (o.Hold == null ? (Guid?)null : o.Hold.ShowId),
                o.EventName, o.ShowStartAt, o.VenueName, o.Currency, o.BuyerTotalMinor,
                Items = o.Items.OrderBy(i => i.TicketTypeId).Select(i => new
                {
                    i.TicketTypeName, i.Quantity, i.UnitPriceMinor,
                    Seats = i.SeatAllocations.OrderBy(s => s.TicketOrdinal).Select(s => s.SeatLabel).ToList()
                }).ToList()
            })
            .ToListAsync(ct);

        var holds = await db.Holds.AsNoTracking()
            .Include(h => h.Items)
            .Where(h => h.ActorId == actorId
                && (h.Status == HoldStatus.Active || h.Status == HoldStatus.Expired)
                && h.ExpiresAt > since
                && !db.Orders.Any(o => o.HoldId == h.Id))
            .OrderByDescending(h => h.ExpiresAt).ThenByDescending(h => h.Id)
            .Take(MaxItems)
            .ToListAsync(ct);

        var items = new List<PendingCheckoutView>(orders.Count + holds.Count);
        foreach (var o in orders)
        {
            var lapsed = OrderStatusRules.EffectiveStatus(o.Status, o.ExpiresAt, now) != OrderStatus.PendingPayment;
            items.Add(new PendingCheckoutView(
                o.HoldId, o.Id, PendingCheckoutStage.Payment,
                lapsed ? PendingCheckoutState.Expired : PendingCheckoutState.PendingPayment,
                Utc(o.ExpiresAt), Utc(o.CreatedAt), o.EventId, o.ShowId, o.EventName,
                o.ShowStartAt is { } start ? Utc(start) : null, o.VenueName,
                o.Currency, o.BuyerTotalMinor, false,
                o.Items.Select(i => new PendingCheckoutLine(i.TicketTypeName, i.Quantity, i.UnitPriceMinor, i.Seats)).ToList()));
        }

        foreach (var hold in holds)
            items.Add(await DescribeHoldAsync(hold, now, ct));

        var ordered = items
            .OrderBy(i => i.Status == PendingCheckoutState.Expired ? 1 : 0)
            .ThenBy(i => i.Status == PendingCheckoutState.Expired ? -i.ExpiresAt.Ticks : i.ExpiresAt.Ticks)
            .Take(MaxItems)
            .ToList();
        return new PendingCheckoutListResponse(ordered, now);
    }

    /// <summary>
    /// Mô tả hold bằng cùng nguồn mà bước tạo đơn dùng để định giá. Thiếu metadata (ghế đã gỡ,
    /// hạng vé ngưng) thì vẫn trả hold với dữ liệu còn biết được thay vì ẩn nó đi — buyer vẫn
    /// cần thấy mình đang giữ chỗ.
    /// </summary>
    private async Task<PendingCheckoutView> DescribeHoldAsync(Hold hold, DateTime now, CancellationToken ct)
    {
        var seatIds = hold.Items.Where(i => i.InventoryUnitId.HasValue).Select(i => i.InventoryUnitId!.Value).ToArray();
        var bucketIds = hold.Items.Where(i => i.BucketId.HasValue).Select(i => i.BucketId!.Value).Distinct().ToArray();
        var seats = seatIds.Length == 0
            ? new Dictionary<Guid, InventorySeatMetadata>()
            : await inventoryMetadata.GetSeatsAsync(seatIds, ct);
        var buckets = bucketIds.Length == 0
            ? new Dictionary<Guid, Guid>()
            : await inventoryMetadata.GetBucketTicketTypeIdsAsync(hold.ShowId, bucketIds, ct);

        var groups = new Dictionary<Guid, (int Quantity, List<string> Seats)>();
        var unresolved = 0;
        foreach (var item in hold.Items.OrderBy(i => i.SelectionOrdinal ?? int.MaxValue).ThenBy(i => i.Id))
        {
            Guid ticketTypeId;
            string? seatLabel = null;
            if (item.InventoryUnitId is { } unitId && seats.TryGetValue(unitId, out var seat))
            {
                ticketTypeId = seat.TicketTypeId;
                seatLabel = seat.SeatLabel;
            }
            else if (item.BucketId is { } bucketId && buckets.TryGetValue(bucketId, out var gaType))
            {
                ticketTypeId = gaType;
            }
            else
            {
                unresolved += item.Quantity;
                continue;
            }

            (int Quantity, List<string> Seats) group = groups.TryGetValue(ticketTypeId, out var existing) ? existing : (0, new List<string>());
            group.Quantity += item.Quantity;
            if (seatLabel is not null) group.Seats.Add(seatLabel);
            groups[ticketTypeId] = group;
        }

        var ticketTypes = groups.Count == 0
            ? new Dictionary<Guid, TicketTypeValidationDto>()
            : await catalogReader.GetBatchByIdsAsync(groups.Keys, ct);
        TicketTypeValidationDto? snapshot = null;
        string? currency = null;
        long? total = 0;
        var lines = new List<PendingCheckoutLine>(groups.Count + 1);
        foreach (var (ticketTypeId, group) in groups.OrderBy(g => g.Key))
        {
            ticketTypes.TryGetValue(ticketTypeId, out var type);
            snapshot ??= type;
            long? unit = null;
            if (type is not null && CurrencyCatalog.IsSupported(type.Currency)
                && (currency is null || string.Equals(currency, type.Currency, StringComparison.OrdinalIgnoreCase)))
            {
                currency ??= type.Currency;
                unit = CurrencyCatalog.ToMinor(type.Price, type.Currency);
            }
            total = unit is null || total is null ? null : total + unit * group.Quantity;
            lines.Add(new PendingCheckoutLine(type?.Name, group.Quantity, unit, group.Seats));
        }
        if (unresolved > 0)
        {
            lines.Add(new PendingCheckoutLine(null, unresolved, null, []));
            total = null;
        }

        var expired = hold.Status != HoldStatus.Active || hold.ExpiresAt <= now;
        return new PendingCheckoutView(
            hold.Id, null, PendingCheckoutStage.BuyerInfo,
            expired ? PendingCheckoutState.Expired : PendingCheckoutState.Active,
            Utc(hold.ExpiresAt), Utc(hold.CreatedAt), snapshot?.EventId, hold.ShowId, snapshot?.EventName,
            snapshot?.ShowStartAt is { } start ? Utc(start) : null, snapshot?.VenueName,
            currency, lines.Count == 0 ? null : total, true, lines);
    }

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private async Task<DateTime> ReadDbNowAsync(CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            const string sql = "SELECT CURRENT_TIMESTAMP AS \"Value\"";
            var now = await db.Database.SqlQueryRaw<DateTime>(sql).ToListAsync(ct);
            if (now.Count > 0) return DateTime.SpecifyKind(now[0], DateTimeKind.Utc);
        }
        return DateTime.UtcNow;
    }
}
