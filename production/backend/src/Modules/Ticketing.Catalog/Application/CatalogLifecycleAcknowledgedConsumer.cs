using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application;

/// <summary>
/// Ack cho các event vòng đời Catalog mà hiện không module nào phản ứng:
/// catalog.event.cancelled, catalog.show.cancelled, catalog.event.rejected,
/// catalog.tickettype.closed. Hủy / duyệt lại / đóng vé là hành động bình thường —
/// Booking đã chặn hold bằng IShowAccessibilityChecker, public DTO đã ẩn suất đã
/// hủy, và việc đóng vé không cần thao tác phía Inventory nữa. Message vẫn được ghi
/// ra outbox làm dấu vết, nhưng nếu không consumer nào nhận thì
/// RoutingOutboxPublisher sẽ retry rồi quarantine một message không bao giờ xử lý
/// được. Consumer này chỉ ghi log và để publisher đánh dấu processed trong inbox.
/// </summary>
public sealed class CatalogLifecycleAcknowledgedConsumer(
    string eventType,
    ILogger<CatalogLifecycleAcknowledgedConsumer> logger) : IOutboxMessageConsumer
{
    public const string ConsumerName = "catalog:lifecycle-ack";

    public string EventType { get; } = eventType;

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        logger.LogInformation(
            "Lifecycle event {EventType} for {AggregateType}/{AggregateId} acknowledged; no cross-module reaction is required.",
            message.EventType, message.AggregateType, message.AggregateId);
        return Task.CompletedTask;
    }
}
