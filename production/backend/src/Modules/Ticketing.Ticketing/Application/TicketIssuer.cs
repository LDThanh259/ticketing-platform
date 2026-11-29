using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;

namespace Ticketing.Ticketing.Application;

/// <summary>Kết quả một lần phát hành — `Created` là số vé mới thực sự được ghi.</summary>
public sealed record TicketIssuanceResult(int Created, int AlreadyIssued)
{
    public bool WasInboxDuplicate { get; init; }
}

public interface ITicketIssuer
{
    /// <summary>
    /// Phát hành vé cho một order ĐÃ ĐƯỢC BACKEND XÁC NHẬN Paid. Idempotent: gọi lại với cùng
    /// order (kể cả từ message khác, replica khác, retry sau lỗi) không tạo vé trùng.
    /// </summary>
    Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct);
    Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct, Guid sourceMessageId) =>
        IssueForPaidOrderAsync(orderId, ct);
    Task<TicketIssuanceResult> IssueForPaidOrderAsync(
        Guid orderId, CancellationToken ct, string consumerName, Guid sourceMessageId) =>
        IssueForPaidOrderAsync(orderId, ct, sourceMessageId);
}

/// <summary>
/// TICKETING-001 — phát hành vé từ <c>payment.confirmed</c>.
///
/// Nguyên tắc:
///  - CHỈ đọc dữ liệu từ DB (order/order_items/holds). Amount, actor và item data do
///    provider/frontend gửi lại trong payload event đều KHÔNG được tin.
///  - Chỉ phát hành khi order.Status == Paid (và PaidAt khác null) — trạng thái do chính
///    PaymentSettlementService ghi trong CÙNG transaction với outbox message, nên đọc được
///    message nghĩa là đọc được Paid.
///  - Idempotency KHÔNG dựa vào kiểm tra ở tầng application:
///      (1) khóa row `orders` bằng SELECT ... FOR UPDATE để serialize mọi lần phát hành cho
///          cùng order, kể cả giữa nhiều replica;
///      (2) UNIQUE (order_item_id, ordinal) ở DB là hàng rào cuối cùng;
///      (3) Id vé là deterministic → replay trả lại đúng id cũ, không sinh id mới.
///  - Dữ liệu vi phạm (order không Paid, order/item sai, payload hỏng) ném
///    <see cref="OutboxPermanentException"/> để outbox quarantine thay vì retry vô hạn.
///    Lỗi hạ tầng và chạm UNIQUE do đường ghi khác vẫn nổi lên để outbox retry.
/// </summary>
public sealed class TicketIssuer(
    TicketingDbContext db,
    IOrderTicketingReader orderReader,
    IOrderSeatAllocationReader allocations,
    ICrossModuleUnitOfWork uow,
    IOutboxRepository outbox,
    IInboxRepository inbox,
    ILogger<TicketIssuer> logger) : ITicketIssuer
{
    public Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct) =>
        IssueCoreAsync(orderId, ct, null, null, false);

    public Task<TicketIssuanceResult> IssueForPaidOrderAsync(Guid orderId, CancellationToken ct, Guid sourceMessageId) =>
        IssueCoreAsync(orderId, ct, sourceMessageId, PaymentConfirmedConsumer.ConsumerName, false);

    public Task<TicketIssuanceResult> IssueForPaidOrderAsync(
        Guid orderId, CancellationToken ct, string consumerName, Guid sourceMessageId) =>
        IssueCoreAsync(orderId, ct, sourceMessageId, consumerName, true);

    private async Task<TicketIssuanceResult> IssueCoreAsync(
        Guid orderId, CancellationToken ct, Guid? sourceMessageId, string? consumerName, bool claimInbox)
    {
        await using var unit = uow;
        var dbNow = await uow.BeginAsync(ct);
        uow.Enlist(db);

        if (claimInbox && sourceMessageId is Guid claimedMessageId && consumerName is not null
            && !await inbox.TryClaimInTransactionAsync(
                consumerName, claimedMessageId.ToString("n"), uow.Connection!, uow.Transaction, ct))
        {
            await uow.CommitAsync(ct);
            return new TicketIssuanceResult(0, 0) { WasInboxDuplicate = true };
        }

        // Serialize mọi lần phát hành cho order này: consumer thứ hai (message khác, replica
        // khác) chờ ở đây rồi đọc thấy vé đã có và không ghi gì thêm.
        // PaymentSettlementService cũng khoá orders nhưng đã commit trước khi message tới
        // đây, nên không có deadlock với nó.
        var order = await orderReader.LockForTicketingAsync(orderId, ct);
        if (order is null)
            throw new OutboxPermanentException(
                $"payment.confirmed references order {orderId} which does not exist.");
        if (order.Status == OrderStatus.Refunded)
        {
            if (sourceMessageId is Guid refundedMessageId)
            {
                await inbox.MarkProcessedAsync(
                    consumerName ?? PaymentConfirmedConsumer.ConsumerName, refundedMessageId.ToString("n"), null,
                    uow.Connection!, uow.Transaction, ct);
            }

            await ClearFailureStateAsync(orderId, ct);
            await uow.CommitAsync(ct);
            logger.LogInformation(
                "Skipping late payment.confirmed for refunded order {OrderId}; no tickets issued.", orderId);
            return new TicketIssuanceResult(0, 0);
        }
        if (order.Status != OrderStatus.Paid || order.PaidAt is null)
            throw new OutboxPermanentException(
                $"Order {orderId} is {order.Status}, not Paid. Refusing to issue tickets.");
        if (order.ShowId is null)
            throw new OutboxPermanentException(
                $"Order {orderId} has no hold; the ticket show cannot be resolved.");
        if (order.Items.Count == 0)
            throw new OutboxPermanentException(
                $"Order {orderId} is Paid but has no items; nothing to issue.");
        if (order.Items.Any(x => x.Quantity <= 0))
            throw new OutboxPermanentException(
                $"Order {orderId} has an item with non-positive quantity.");

        var itemIds = order.Items.Select(x => x.Id).ToArray();
        var taken = (await db.Tickets.AsNoTracking()
                .Where(x => itemIds.Contains(x.OrderItemId))
                .Select(x => new { x.OrderItemId, x.Ordinal })
                .ToListAsync(ct))
            .Select(x => (x.OrderItemId, x.Ordinal))
            .ToHashSet();

        // D10a: allocation ghế đến từ contract Booking, KHÔNG tự tra Inventory/Catalog ở đây —
        // metadata phải là ảnh chụp lúc mua, vì show có thể đã bỏ/đổi map sau đó.
        var seatByTicket = (await allocations.GetByOrderAsync(orderId, ct))
            .GroupBy(a => a.OrderItemId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(a => a.TicketOrdinal));

        if (seatByTicket.Any(group => !itemIds.Contains(group.Key)
            || group.Value.Values.Any(seat => seat.ShowId != order.ShowId.Value
                || seat.TicketOrdinal <= 0 || seat.InventoryUnitId == Guid.Empty)))
            throw new OutboxPermanentException($"Order {orderId} has a seat snapshot belonging to a different show/item.");

        var created = 0;
        foreach (var item in order.Items)
        {
            // Dòng CÓ allocation là vé reserved và số allocation phải khớp số vé; dòng KHÔNG có
            // allocation là vé GA. Lệch là dữ liệu allocation hỏng → dừng issuance thay vì phát
            // vé thiếu snapshot.
            var seats = seatByTicket.GetValueOrDefault(item.Id);
            if (seats is { Count: > 0 } && (seats.Count != item.Quantity
                || seats.Keys.Any(ordinal => ordinal < 1 || ordinal > item.Quantity)))
                throw new OutboxPermanentException(
                    $"Order {orderId} item {item.Id} has {seats.Count} seat allocations for {item.Quantity} tickets.");

            for (var ordinal = 1; ordinal <= item.Quantity; ordinal++)
            {
                if (!taken.Add((item.Id, ordinal))) continue;   // admission unit này đã có vé
                var seat = seats?.GetValueOrDefault(ordinal);
                db.Tickets.Add(new Ticket
                {
                    // Deterministic: cùng (order item, ordinal) luôn cho cùng id, nên replay
                    // trả về đúng vé cũ thay vì tạo vé thứ hai.
                    Id = TicketId(item.Id, ordinal),
                    OrderItemId = item.Id,
                    Ordinal = ordinal,
                    ShowId = order.ShowId.Value,
                    EventName = order.EventName,
                    ShowStartAt = order.ShowStartAt,
                    VenueName = order.VenueName,
                    ActorId = order.ActorId,
                    Status = TicketStatus.Issued,
                    TokenVersion = 1,
                    CreatedAt = dbNow,

                    // Vé GA không có ghế nên cả bốn trường để null. Vé reserved chép nguyên
                    // metadata Booking đã chụp lúc tạo order.
                    InventoryUnitId = seat?.InventoryUnitId,
                    SeatLabel = seat?.SeatLabel,
                    SectionId = seat?.SectionId,
                    MapVersionId = null
                });
                created++;
            }
        }

        await db.SaveChangesAsync(ct);
        if (created > 0)
        {
            await outbox.WriteAsync(
                "order", orderId.ToString("D"), "ticket.issued",
                new { orderId }, uow.Connection!, uow.Transaction, ct);
        }
        if (sourceMessageId is Guid messageId)
        {
            await inbox.MarkProcessedAsync(
                consumerName ?? PaymentConfirmedConsumer.ConsumerName, messageId.ToString("n"), null,
                uow.Connection!, uow.Transaction, ct);
        }
        await ClearFailureStateAsync(orderId, ct);
        await uow.CommitAsync(ct);

        if (created > 0)
        {
            // KHÔNG log actor/tokens/URL provider — chỉ id nội bộ đã chuẩn hoá.
            logger.LogInformation(
                "Issued {Created} tickets for order {OrderId} (show {ShowId}); {Existing} already existed.",
                created, orderId, order.ShowId, taken.Count - created);
        }

        return new TicketIssuanceResult(created, taken.Count - created);
    }

    private async Task ClearFailureStateAsync(Guid orderId, CancellationToken ct)
    {
        var failures = db.TicketIssuanceFailures.Where(failure => failure.OrderId == orderId);
        if (db.Database.IsRelational())
        {
            await failures.ExecuteDeleteAsync(ct);
            return;
        }

        db.TicketIssuanceFailures.RemoveRange(await failures.ToListAsync(ct));
    }

    /// <summary>
    /// UUID version 5 (SHA-256, namespace "ticketing:ticket:v1") lấy từ (orderItemId, ordinal).
    /// Không dùng <see cref="Guid.NewGuid"/>: replay phải trả lại CÙNG id, và id là một nửa
    /// của ràng buộc duy nhất ở DB.
    /// </summary>
    public static Guid TicketId(Guid orderItemId, int ordinal)
    {
        var hash = SHA256.HashData(
            Encoding.UTF8.GetBytes($"ticketing:ticket:v1:{orderItemId:N}:{ordinal}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);   // version 5
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);   // variant RFC 4122
        return new Guid(bytes);
    }
}
