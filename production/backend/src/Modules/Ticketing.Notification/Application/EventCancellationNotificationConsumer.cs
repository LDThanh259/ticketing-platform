using System.Text.Json;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Domain.Entities;

namespace Ticketing.Notification.Application;

/// <summary>Sends an idempotent notice to buyers when a published event or show is cancelled.</summary>
public sealed class EventCancellationNotificationConsumer(
    string eventType,
    INotificationService notifications,
    IBookingOrderReader orders,
    ICatalogEventReader events,
    ICatalogShowScheduleReader schedule,
    ILogger<EventCancellationNotificationConsumer> logger) : IOutboxMessageConsumer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public string EventType { get; } = eventType;
    public string ConsumerName => "notification:event-cancellation-email";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        Guid[] showIds;
        string reason;
        if (message.EventType == CatalogEventTypes.EventCancelled)
        {
            var payload = JsonSerializer.Deserialize<EventCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("EventCancelled payload is empty.");
            // Ban tổ chức chọn tự báo người mua: không gửi thư, nhưng vẫn xử lý xong message.
            if (!payload.NotifyBuyers) return;
            showIds = (await events.GetShowIdsByEventAsync(payload.EventId, ct)).ToArray();
            reason = payload.Reason;
        }
        else if (message.EventType == CatalogEventTypes.ShowCancelled)
        {
            var payload = JsonSerializer.Deserialize<ShowCancelledIntegrationEvent>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("ShowCancelled payload is empty.");
            showIds = [payload.ShowId];
            reason = "Suất diễn đã bị hủy. Vui lòng không đến địa điểm tổ chức.";
        }
        else
        {
            throw new InvalidOperationException($"Unsupported cancellation event {message.EventType}.");
        }

        var orderIds = await orders.ListNotifiableOrderIdsAsync(showIds, ct);
        foreach (var orderId in orderIds)
        {
            var context = await BookingNotificationContext.LoadAsync(
                orders, events, schedule, orderId, ct, logger);
            if (context is null) continue;

            await BookingNotificationContext.SendAsync(
                notifications,
                context,
                NotificationTemplateConstants.BookingCancelled,
                NotificationType.Payment,
                new Dictionary<string, object> { ["Reason"] = reason },
                $"event-cancellation:{message.Id:D}:{context.OrderId:D}",
                logger,
                ct);
        }

        logger.LogInformation(
            "Cancellation notice processed for {OrderCount} order(s), event type {EventType}.",
            orderIds.Count, message.EventType);
    }
}
