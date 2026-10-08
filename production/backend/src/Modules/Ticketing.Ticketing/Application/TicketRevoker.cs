using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Kết quả một lần thu hồi — <see cref="Revoked"/> là số vé chuyển sang thu hồi lần này.</summary>
/// <param name="Revoked">Số vé vừa được thu hồi.</param>
/// <param name="AlreadyRevoked">Số vé đã thu hồi từ trước (replay/retry).</param>
/// <param name="Skipped">Số vé được yêu cầu bỏ qua qua <c>skipTicketIds</c>.</param>
/// <param name="RevokedAfterCheckIn">
/// Số vé đã có check-in Accepted rồi mới bị thu hồi (D15). Lịch sử check-in được giữ nguyên;
/// con số này là tín hiệu manual-review mà vận hành cần để rà lại vé đã vào cổng rồi hoàn tiền.
/// </param>
public sealed record TicketRevocationResult(
    int Revoked, int AlreadyRevoked, int Skipped, int RevokedAfterCheckIn = 0);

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

    Task<TicketRevocationResult> RevokeOrderForMessageAsync(
        Guid orderId, string reason, Guid sourceMessageId, CancellationToken ct) =>
        RevokeOrderAsync(orderId, reason, ct);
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
/// <para><b>D15 (chốt 2026-10-02):</b> vé đã có check-in Accepted vẫn bị thu hồi — lịch sử
/// Accepted của Admission giữ nguyên, token mất hiệu lực cho mọi lần dùng sau, và mỗi vé như
/// vậy ghi một dòng audit <c>ticket.revoked_after_checkin</c> + log cảnh báo để vận hành rà
/// lại. Trạng thái "đã quét" do Admission sở hữu và hỏi qua <see cref="IAcceptedTicketLookup"/>;
/// module này không đọc bảng của Admission.</para>
///
/// <para><b>Không suy trạng thái check-in từ Ticketing.</b> Vé nào Admission báo đã nhận
/// được truyền vào <c>skipTicketIds</c> sẽ KHÔNG bị thu hồi tự động — dành cho thao tác thủ
/// công có kiểm soát, không dùng trong đường refund.</para>
/// </summary>
public sealed class TicketRevoker(
    TicketingDbContext db,
    BookingDbContext booking,
    ICrossModuleUnitOfWork uow,
    IAcceptedTicketLookup acceptedTickets,
    IAuditLogWriter audit,
    IInboxRepository inbox,
    ILogger<TicketRevoker> logger) : ITicketRevoker
{
    /// <summary>Mã lý do dùng khi vé bị thu hồi vì order đã hoàn tiền.</summary>
    public const string PaymentRefundedReason = "payment_refunded";

    /// <summary>Hành động audit cho vé đã vào cổng rồi mới bị thu hồi (D15).</summary>
    public const string RevokedAfterCheckInAction = "ticket.revoked_after_checkin";

    public async Task<TicketRevocationResult> RevokeOrderAsync(
        Guid orderId,
        string reason,
        CancellationToken ct,
        IReadOnlySet<Guid>? skipTicketIds = null)
        => await RevokeOrderCoreAsync(orderId, reason, ct, skipTicketIds, null);

    public Task<TicketRevocationResult> RevokeOrderForMessageAsync(
        Guid orderId, string reason, Guid sourceMessageId, CancellationToken ct) =>
        RevokeOrderCoreAsync(orderId, reason, ct, null, sourceMessageId);

    private async Task<TicketRevocationResult> RevokeOrderCoreAsync(
        Guid orderId,
        string reason,
        CancellationToken ct,
        IReadOnlySet<Guid>? skipTicketIds,
        Guid? sourceMessageId)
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

        // D15 hỏi Admission vé nào đã vào cổng. Hỏi SAU khi đã khóa hết dòng vé, trong cùng
        // lúc sắp ghi: lần quét vé giữ CHUNG điểm serialize này, nên khi ta đang giữ khóa thì
        // một check-in chưa commit buộc phải chờ, còn check-in đã commit thì luôn nhìn thấy
        // (READ COMMITTED). Hỏi trước khi khóa thì một lần quét kịp commit ở khe giữa hai câu
        // lệnh sẽ không được tính: vé bị thu hồi mà không có audit manual-review.
        var revoked = 0;
        var already = 0;
        var skipped = 0;
        var toRevoke = new List<(Ticket Ticket, TicketStateSnapshot State)>(tickets.Count);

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
                // Thao tác thủ công đã quyết định giữ vé: không thu hồi tự động.
                skipped++;
                logger.LogWarning(
                    "Order {OrderId} refunded but ticket {TicketId} is in the skip list; not revoked automatically.",
                    orderId, ticket.Id);
                continue;
            }

            toRevoke.Add((ticket, locked));
        }

        // Một lần hỏi cho cả order thay vì từng vé — an toàn vì mọi vé trong toRevoke đang bị
        // khóa, không lần quét nào commit thêm được trong lúc này.
        IReadOnlySet<Guid> acceptedIds =
            await acceptedTickets.GetAcceptedTicketIdsAsync(
                toRevoke.Select(item => item.Ticket.Id).ToArray(), ct);

        var revokedAfterCheckIn = 0;
        foreach (var (ticket, locked) in toRevoke)
        {
            ticket.Status = TicketStatus.Revoked;
            ticket.RevokedAt = dbNow;
            ticket.RevokeReason = reason;
            ticket.TokenVersion = locked.TokenVersion + 1;
            revoked++;

            if (acceptedIds.Contains(ticket.Id)) revokedAfterCheckIn++;
        }

        if (revoked > 0)
        {
            // Audit D15 ghi TRONG transaction thu hồi, không phải sau commit. Ghi sau commit
            // thì hỏng là mất hẳn tín hiệu manual-review: vé đã thu hồi, outbox ACK, chỉ còn
            // dòng log lỗi. Ở đây hỏng ⇒ rollback cả phần thu hồi ⇒ message thử lại được và không
            // có trạng thái nửa vời (vé chết mà không có vết, hoặc vết mà vé còn sống).
            await WriteRevokedAfterCheckInAuditAsync(
                orderId, reason, toRevoke.Select(item => item.Ticket), acceptedIds, dbNow, ct);

            await db.SaveChangesAsync(ct);
            await MarkInboxInTransactionAsync(sourceMessageId, ct);
            await uow.CommitAsync(ct);

            // KHÔNG log actor hay token; chỉ id nội bộ đã chuẩn hoá.
            logger.LogInformation(
                "Revoked {Revoked} ticket(s) for order {OrderId}; {Existing} already revoked, {Skipped} skipped, {AfterCheckIn} had already been admitted.",
                revoked, orderId, already, skipped, revokedAfterCheckIn);
        }
        else
        {
            await MarkInboxInTransactionAsync(sourceMessageId, ct);
            await uow.CommitAsync(ct);
        }

        return new TicketRevocationResult(revoked, already, skipped, revokedAfterCheckIn);
    }

    private Task MarkInboxInTransactionAsync(Guid? sourceMessageId, CancellationToken ct) =>
        sourceMessageId is Guid messageId
            ? inbox.MarkProcessedAsync(PaymentRefundedConsumer.ConsumerName, messageId.ToString("n"), null,
                uow.Connection!, uow.Transaction, ct)
            : Task.CompletedTask;

    /// <summary>
    /// D15: một dòng audit cho MỖI vé đã vào cổng rồi mới bị thu hồi. Không có vé nào bị bỏ qua
    /// âm thầm — đây là chỗ người vận hành phát hiện "vé đã dùng nhưng khách được hoàn tiền".
    ///
    /// <para>Ghi bằng <c>WriteInTransactionAsync</c> của chính transaction thu hồi: lỗi ghi làm
    /// rollback cả hai, nên tín hiệu manual-review không bao giờ nằm trên đĩa mà thiếu vé tương
    /// ứng. Cố ý KHÔNG bọc try/catch nuốt lỗi — nuốt ở đây là mất đúng dấu vết mà D15 sinh ra
    /// để bắt, và người bị ảnh hưởng thì không phải hệ thống mà là khách đã vào cổng.</para>
    /// </summary>
    private async Task WriteRevokedAfterCheckInAuditAsync(
        Guid orderId, string reason, IEnumerable<Ticket> revokedTickets,
        IReadOnlySet<Guid> acceptedIds, DateTimeOffset at, CancellationToken ct)
    {
        foreach (var ticket in revokedTickets)
        {
            if (ticket.Status != TicketStatus.Revoked || !acceptedIds.Contains(ticket.Id)) continue;

            var entry = new AuditLogEntry(
                Guid.NewGuid(),
                // Actor = hệ thống: sự kiện này do payment.refunded kích hoạt, không có người dùng.
                null,
                RevokedAfterCheckInAction,
                "ticket",
                ticket.Id.ToString(),
                new AuditMetadata(
                    new Dictionary<string, object?>
                    {
                        ["orderId"] = orderId.ToString(),
                        ["showId"] = ticket.ShowId.ToString(),
                        ["reason"] = reason,
                        ["tokenVersion"] = ticket.TokenVersion.ToString(),
                        // Nhãn rõ để tìm nhanh trong audit log; KHÔNG ghi id vé đã nhận ở đây
                        // để tránh lặp PII-like id giữa hai module.
                        ["needsManualReview"] = "true"
                    }),
                IpAddress: null,
                UserAgent: null,
                at);

            // Audit và thu hồi cùng transaction. ticket.TokenVersion đã được đặt thành
            // locked.TokenVersion + 1 ngay trong vòng lặp trước đó (biến trong bộ nhớ đã đổi,
            // SaveChanges chưa chạy cũng không đổi giá trị đó), nên đọc ở đây CHÍNH LÀ số mới.
            // Trước đây là `ticket.TokenVersion + 1.ToString()`: C# đọc 1.ToString() là chuỗi
            // "1" rồi cộng int + string ⇒ version 5 ra "51", metadata sai lệch với vé.
            if (uow.Connection is not { } connection || uow.Transaction is not { } transaction)
            {
                // Chỉ xảy ra khi chạy ngoài relational (test in-memory). Không có transaction
                // thì không thể bảo đảm "vé thu hồi và có vết cùng nhau" — nên ném thay vì ghi
                // im lặng, để không lặp lại đúng lỗi mà chính thay đổi này sửa.
                throw new InvalidOperationException(
                    "Revoking a refunded ticket requires a database transaction to write its audit entry atomically.");
            }
            await audit.WriteInTransactionAsync(entry, connection, transaction, ct);
        }
    }

    private async Task LockOrderAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """SELECT "Id" FROM "orders" WHERE "Id" = @id FOR UPDATE""", uow.Connection, uow.Transaction);
        command.Parameters.Add(new NpgsqlParameter("id", orderId));
        await command.ExecuteNonQueryAsync(ct);
    }
}
