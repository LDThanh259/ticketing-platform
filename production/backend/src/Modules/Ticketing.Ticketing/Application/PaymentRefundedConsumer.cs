using System.Text.Json;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// Payload <c>payment.refunded</c> do <c>PaymentSettlementService</c> ghi SAU KHI đã xác minh
/// tiền hoàn (amount/currency khớp cả attempt và exception). Producer ghi object thô nên JSON
/// ra camelCase; consumer đọc case-insensitive giống <see cref="PaymentConfirmedConsumer"/>.
///
/// <para>Không PII: payload chỉ có id attempt/order và số tiền — không tên, email, số điện
/// thoại. <c>providerRefundReference</c> KHÔNG được log (nó là định danh phía provider).</para>
/// </summary>
public sealed record PaymentRefundedEvent(
    Guid? AttemptId,
    Guid? OrderId,
    long? AmountMinor,
    string? Currency,
    string? ProviderRefundReference,
    bool OrderRemainsPaid = false);

/// <summary>
/// TICKETING-003 — consumer THẬT cho <c>payment.refunded</c>: thu hồi vé đã phát hành.
///
/// <para>Trước đây event này không có consumer ⇒ <c>RoutingOutboxPublisher</c> ném
/// <c>OutboxConsumerMissingException</c> và message bị retry rồi quarantine: khách được hoàn
/// tiền nhưng vé vẫn còn hiệu lực.</para>
///
/// <para>Hợp đồng với outbox: KHÔNG nuốt exception. Lỗi dữ liệu → <see cref="OutboxPermanentException"/>
/// (quarantine); lỗi hạ tầng → nổi lên để retry. Dedup mức nghiệp vụ thuộc
/// <see cref="TicketRevoker"/> (idempotent theo trạng thái vé).</para>
///
/// <para><b>Policy D15 (chưa chốt — đề xuất của agent).</b> Hoàn tiền đã được Payment xác minh
/// thì tự động thu hồi toàn bộ vé của order đó. Vé nào Admission báo đã check-in được bỏ qua và
/// ghi log cảnh báo để người vận hành xử lý; giá trị cụ thể của chính sách này cần owner
/// (Product + Finance + Operations) xác nhận.</para>
/// </summary>
public sealed class PaymentRefundedConsumer(
    ITicketRevoker revoker,
    ILogger<PaymentRefundedConsumer> logger) : IOutboxMessageConsumer
{
    /// <summary>Tên consumer cho inbox dedup — unique theo module + event.</summary>
    public const string ConsumerName = "ticketing:payment-refunded";

    private static readonly JsonSerializerOptions JsonOptions =
        new() { PropertyNameCaseInsensitive = true };

    public string EventType => "payment.refunded";

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        PaymentRefundedEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<PaymentRefundedEvent>(message.PayloadJson, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            throw new OutboxPermanentException(
                $"Cannot deserialize PaymentRefundedEvent from message {message.Id}.", ex);
        }

        if (evt is null || evt.OrderId is not Guid orderId || orderId == Guid.Empty)
            throw new OutboxPermanentException(
                $"payment.refunded message {message.Id} carries no usable orderId.");

        if (evt.OrderRemainsPaid)
        {
            logger.LogInformation(
                "payment.refunded {MessageId} settled an extra capture for order {OrderId}; the order remains Paid and tickets stay valid.",
                message.Id, orderId);
            return;
        }

        var result = await revoker.RevokeOrderForMessageAsync(
            orderId, TicketRevoker.PaymentRefundedReason, message.Id, ct);

        if (result.Revoked == 0)
        {
            // Replay hoặc order chưa phát hành vé nào — không phải lỗi.
            logger.LogInformation(
                "payment.refunded {MessageId} for order {OrderId} revoked nothing; {Existing} already revoked, {Skipped} skipped.",
                message.Id, orderId, result.AlreadyRevoked, result.Skipped);
        }
    }
}
