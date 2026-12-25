using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;

namespace Ticketing.Booking.Application.Queries;

/// <summary>Thông tin chuyển khoản cho buyer chọn "Thanh toán với ban tổ chức".</summary>
/// <param name="Available">false khi sự kiện chưa khai báo số tài khoản: buyer cần liên hệ ban tổ chức.</param>
/// <param name="Reference">Nội dung chuyển khoản — mã đơn ngắn mà ban tổ chức dùng để đối chiếu.</param>
public sealed record OrderTransferInstructionsView(
    bool Available,
    string Reference,
    long AmountMinor,
    string Currency,
    DateTime ExpiresAt,
    string? BankName,
    string? BankBranch,
    string? AccountNumber,
    string? AccountHolder);

public enum OrderTransferInstructionsOutcome { Found, NotFound, NotPayable }

public sealed record OrderTransferInstructionsResult(
    OrderTransferInstructionsOutcome Outcome, OrderTransferInstructionsView? View = null);

/// <summary>
/// Chỉ chủ đơn thấy được, và chỉ khi đơn còn chờ thanh toán và chưa hết hạn giữ chỗ: tài khoản
/// ngân hàng của ban tổ chức không thuộc dữ liệu công khai của sự kiện. Đơn của actor khác trả
/// NotFound như đơn không tồn tại.
/// </summary>
public sealed class OrderTransferInstructionsQuery(BookingDbContext db, ICatalogEventPayeeReader payees)
{
    public async Task<OrderTransferInstructionsResult> GetAsync(Guid orderId, Guid actorId, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId && o.ActorId == actorId)
            .Select(o => new { o.Id, o.Status, o.ExpiresAt, o.EventId, o.BuyerTotalMinor, o.Currency })
            .SingleOrDefaultAsync(ct);
        if (order is null) return new(OrderTransferInstructionsOutcome.NotFound);

        var now = await ReadDbNowAsync(ct);
        if (order.Status != OrderStatus.PendingPayment || Utc(order.ExpiresAt) <= now)
            return new(OrderTransferInstructionsOutcome.NotPayable);

        var payee = order.EventId is Guid eventId ? await payees.GetPayeeAsync(eventId, ct) : null;
        return new(OrderTransferInstructionsOutcome.Found, new OrderTransferInstructionsView(
            payee is not null,
            ReferenceFor(order.Id),
            order.BuyerTotalMinor,
            order.Currency,
            Utc(order.ExpiresAt),
            payee?.BankName,
            payee?.BankBranch,
            payee?.AccountNumber,
            payee?.AccountHolder));
    }

    /// <summary>8 ký tự đầu của mã đơn, viết hoa — cùng dạng "#5CA3F59E" buyer và ban tổ chức thấy.</summary>
    public static string ReferenceFor(Guid orderId) => orderId.ToString("N")[..8].ToUpperInvariant();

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

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
