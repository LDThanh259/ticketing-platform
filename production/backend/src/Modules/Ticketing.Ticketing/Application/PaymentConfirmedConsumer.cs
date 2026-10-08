using System.Text.Json;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// Payload <c>payment.confirmed</c> do <c>PaymentSettlementService</c> ghi trong cùng
/// transaction với transition order → Paid. Producer ghi object thô
/// <c>new { attemptId, orderId }</c> nên JSON ra camelCase; consumer PHẢI đọc
/// case-insensitive (xem <see cref="JsonOptions"/>).
/// </summary>
public sealed record PaymentConfirmedEvent(Guid? AttemptId, Guid? OrderId);

/// <summary>
/// TICKETING-001 — consumer thật cho <c>payment.confirmed</c>: phát hành vé idempotent.
///
/// Trước đây event này KHÔNG có consumer nào, nên <c>RoutingOutboxPublisher</c> ném
/// <c>OutboxConsumerMissingException</c> và mọi message bị retry rồi quarantine — tức là
/// tiền đã thu đúng mà khách không bao giờ nhận được vé.
///
/// Hợp đồng với outbox:
///   - KHÔNG nuốt exception. Lỗi dữ liệu → <see cref="OutboxPermanentException"/> (quarantine);
///     lỗi hạ tầng → nổi lên để worker retry. Cả hai đều khiến publisher KHÔNG đánh dấu
///     inbox processed, nên event không bao giờ bị coi là xong khi vé chưa phát hành xong.
///   - Dedup mức message do publisher (inbox theo ConsumerName + messageId). Dedup mức
///     NGHIỆP VỤ (hai message khác nhau cho cùng order) do <see cref="TicketIssuer"/>:
///     khoá order + UNIQUE(order_item_id, ordinal) + id deterministic.
/// </summary>
public sealed class PaymentConfirmedConsumer(
    ITicketIssuer issuer,
    ILogger<PaymentConfirmedConsumer> logger) : IOutboxMessageConsumer
{
    /// <summary>Tên consumer cho inbox dedup — unique theo module + event.</summary>
    public const string ConsumerName = "ticketing:payment-confirmed";

    /// <summary>
    /// Outbox serialize payload nguyên xi (không áp camelCase policy), còn property của
    /// record là PascalCase. Đọc case-SENSITIVE ⇒ <c>orderId</c> không khớp <c>OrderId</c>
    /// ⇒ MỌI message thật bị quarantine và không vé nào được phát hành.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions =
        new() { PropertyNameCaseInsensitive = true };

    public string EventType => "payment.confirmed";

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        PaymentConfirmedEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<PaymentConfirmedEvent>(message.PayloadJson, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            throw new OutboxPermanentException(
                $"Cannot deserialize PaymentConfirmedEvent from message {message.Id}.", ex);
        }

        if (evt is null || evt.OrderId is not Guid orderId || orderId == Guid.Empty)
            throw new OutboxPermanentException(
                $"payment.confirmed message {message.Id} carries no usable orderId.");

        var result = await issuer.IssueForPaidOrderAsync(orderId, ct, message.Id);
        if (result.Created == 0)
        {
            logger.LogInformation(
                "payment.confirmed {MessageId} for order {OrderId} replayed; {Existing} tickets already issued.",
                message.Id, orderId, result.AlreadyIssued);
        }
    }
}
