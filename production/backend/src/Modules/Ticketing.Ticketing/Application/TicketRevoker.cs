using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Kết quả một lần thu hồi — <see cref="Revoked"/> là số vé chuyển sang thu hồi lần này.</summary>
public sealed record TicketRevocationResult(int Revoked, int AlreadyRevoked, int Skipped);

/// <summary>
/// TICKETING-003 — thu hồi vé của một order đã hoàn tiền.
/// </summary>
public interface ITicketRevoker
{
    /// <summary>
    /// Thu hồi mọi vé còn hiệu lực của <paramref name="orderId"/>. Idempotent: gọi lại với cùng
    /// order (retry, replay outbox, hai replica) không tăng <c>TokenVersion</c> lần hai.
    /// Vé có id trong <paramref name="skipTicketIds"/> không bị thu hồi (ví dụ đã check-in).
    /// </summary>
    Task<TicketRevocationResult> RevokeOrderAsync(
        Guid orderId,
        string reason,
        CancellationToken ct,
        IReadOnlySet<Guid>? skipTicketIds = null);
}

/// <summary>
/// TICKETING-003 — thu hồi vé khi hoàn tiền, chạy từ consumer <c>payment.refunded</c>.
///
/// <para><b>Serialize với phát hành và với quét vé (D11).</b> Dùng CHÍNH một điểm serialize của
/// <see cref="TicketIssuer"/>: <c>SELECT ... FOR UPDATE</c> trên row <c>orders</c>. Nhờ vậy
/// phát hành và thu hồi của cùng order không thể chạy đồng thời — nếu không, một vé có thể vừa
/// được phát hành vừa bị thu hồi với thứ tự không xác định. Thêm nữa, từng vé còn bị khóa bằng
/// <see cref="TicketRowLock"/> — cùng hằng số SQL mà <c>ITicketStateGuard</c> dùng cho quét vé,
/// nên thu hồi không thể chen vào giữa lúc một vé đang được check-in.</para>
///
/// <para><b>Vô hiệu token.</b> Mỗi vé được thu hồi tăng <c>TokenVersion</c>, nên mọi QR đã
/// phát trước đó không còn khớp (TICKETING-002 dùng <c>TokenVersion</c> trong payload).</para>
///
/// <para><b>Không suy trạng thái check-in từ Ticketing.</b> Theo phương án D11 mà agent đề xuất
/// (chưa chốt), trạng thái đã dùng do Admission sở hữu. Vé nào Admission báo đã check-in
/// được truyền vào <c>skipTicketIds</c> và KHÔNG bị thu hồi tự động — thu hồi như vậy sẽ gây
/// mâu thuẫn dữ liệu giữa hai module. Vé không có trong danh sách thì vẫn thu hồi bình thường.</para>
/// </summary>
public sealed class TicketRevoker(
    TicketingDbContext db,
    BookingDbContext booking,
    ICrossModuleUnitOfWork uow,
    ILogger<TicketRevoker> logger) : ITicketRevoker
{
    /// <summary>Mã lý do dùng khi vé bị thu hồi vì order đã hoàn tiền.</summary>
    public const string PaymentRefundedReason = "payment_refunded";

    public async Task<TicketRevocationResult> RevokeOrderAsync(
        Guid orderId,
        string reason,
        CancellationToken ct,
        IReadOnlySet<Guid>? skipTicketIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        await using var unit = uow;
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(db);
        uow.Enlist(booking);

        // Cùng điểm serialize với TicketIssuer: mọi lần phát hành/thu hồi của order này
        // xếp hàng sau nhau, không chen nhau giữa nhiều replica.
        if (booking.Database.IsRelational())
            await LockOrderAsync(orderId, ct);

        if (!await booking.Orders.AsNoTracking().AnyAsync(o => o.Id == orderId, ct))
            throw new OutboxPermanentException(
                $"payment.refunded references order {orderId} which does not exist.");

        // `tickets` và `order_items` thuộc hai DbContext khác nhau nên EF không dịch được
        // cross-context join: lấy id dòng order trước (rất nhỏ), rồi truy vấn vé theo IN.
        var itemIds = await booking.OrderItems.AsNoTracking()
            .Where(i => i.OrderId == orderId)
            .Select(i => i.Id)
            .ToArrayAsync(ct);

        var tickets = await db.Tickets
            .Where(t => itemIds.Contains(t.OrderItemId))
            .ToListAsync(ct);

        var revoked = 0;
        var already = 0;
        var skipped = 0;
        foreach (var ticket in tickets)
        {
            // D11: khóa dòng vé bằng CHUNG điểm serialize mà quét vé của Admission dùng.
            // Nhờ đó "đang quét" và "đang thu hồi" không thể cùng thắng: ai giữ khóa trước thì
            // người còn lại đọc trạng thái đã thay đổi và phải xử lý lại.
            // Quyết định dựa trên giá trị ĐỌC DƯỚI KHÓA, không dựa trên entity đã load trước đó.
            TicketStateSnapshot? locked = null;
            if (db.Database.IsRelational())
                locked = await TicketRowLock.LockAsync(uow, ticket.Id, ct);
            else
                locked = TicketStateReader.ToSnapshot(ticket.Id, ticket.ShowId, ticket.Status,
                    ticket.TokenVersion, ticket.SeatLabel, ticket.SectionId);

            if (locked is null) continue;                       // vé biến mất giữa chừng: coi như bỏ qua
            if (locked.State == TicketState.Revoked) { already++; continue; }

            if (skipTicketIds is not null && skipTicketIds.Contains(ticket.Id))
            {
                // Vé đã check-in: Admission đang giữ trạng thái used, thu hồi tự động sẽ
                // tạo mâu thuẫn. Để người vận hành xử lý theo runbook.
                skipped++;
                logger.LogWarning(
                    "Order {OrderId} refunded but ticket {TicketId} is in the skip list (already used); not revoked automatically.",
                    orderId, ticket.Id);
                continue;
            }

            ticket.Status = TicketStatus.Revoked;
            ticket.RevokedAt = dbNow;
            ticket.RevokeReason = reason;
            ticket.TokenVersion = locked.TokenVersion + 1;
            revoked++;
        }

        if (revoked > 0)
        {
            await db.SaveChangesAsync(ct);
            await uow.CommitAsync(ct);

            // KHÔNG log actor hay token; chỉ id nội bộ đã chuẩn hoá.
            logger.LogInformation(
                "Revoked {Revoked} ticket(s) for order {OrderId}; {Existing} already revoked, {Skipped} skipped.",
                revoked, orderId, already, skipped);
        }
        else
        {
            await uow.CommitAsync(ct);
        }

        return new TicketRevocationResult(revoked, already, skipped);
    }

    private async Task LockOrderAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""", uow.Connection, uow.Transaction);
        command.Parameters.Add(new NpgsqlParameter("id", orderId));
        await command.ExecuteNonQueryAsync(ct);
    }
}