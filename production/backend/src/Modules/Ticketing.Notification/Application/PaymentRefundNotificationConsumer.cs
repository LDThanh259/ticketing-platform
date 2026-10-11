using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application;

/// <summary>Sends buyer updates when a refund is submitted and when the provider confirms it.</summary>
public sealed class PaymentRefundNotificationConsumer(
    string eventType,
    INotificationService notifications,
    IBookingOrderReader orders,
    ICatalogEventReader events,
    ICatalogShowScheduleReader schedule,
    ILogger<PaymentRefundNotificationConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public string EventType { get; } = eventType;

    public string ConsumerName => EventType == "payment.refund_requested"
        ? "notification:payment-refund-requested"
        : "notification:payment-refund-completed";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        RefundNotice? notice;
        try
        {
            notice = JsonSerializer.Deserialize<RefundNotice>(message.PayloadJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new OutboxPermanentException(
                $"Cannot deserialize {EventType} message {message.Id}.", ex);
        }

        if (notice?.OrderId is not Guid orderId || orderId == Guid.Empty)
            throw new OutboxPermanentException($"{EventType} message {message.Id} has no usable orderId.");

        var context = await BookingNotificationContext.LoadAsync(
            orders, events, schedule, orderId, ct, logger);
        if (context is null) return;
        if (string.IsNullOrWhiteSpace(context.BuyerEmail))
            throw new OutboxPermanentException(
                $"{EventType} message {message.Id} has no buyer email recipient.");

        var requested = EventType == "payment.refund_requested";
        var template = requested
            ? NotificationTemplateConstants.RefundRequested
            : NotificationTemplateConstants.RefundCompleted;
        var extras = requested
            ? new Dictionary<string, object> { ["Reason"] = notice.Reason ?? "Yêu cầu hoàn tiền" }
            : new Dictionary<string, object>();

        await BookingNotificationContext.SendAsync(
            notifications,
            context,
            template,
            NotificationType.Payment,
            extras,
            BuildDedupKey(notice.ExceptionId, requested, message.Id),
            logger,
            ct);
    }

    private static string BuildDedupKey(Guid? exceptionId, bool requested, Guid messageId) =>
        exceptionId is Guid id && id != Guid.Empty
            ? $"payment-refund:{id:D}:{(requested ? "requested" : "completed")}"
            : $"{(requested ? "payment-refund-requested" : "payment-refund-completed")}:{messageId:D}";

    private sealed record RefundNotice(Guid? OrderId, string? Reason, Guid? ExceptionId);
}
