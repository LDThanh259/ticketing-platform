using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

/// <summary>
/// Hủy / duyệt lại / đóng vé là hành động bình thường. Nếu không consumer nào nhận
/// các event vòng đời này thì RoutingOutboxPublisher retry rồi quarantine message
/// không bao giờ xử lý được. Regression: mọi event type Catalog phát ra mà không
/// module nào phản ứng phải được dispatch và đánh dấu processed trong inbox.
/// </summary>
public sealed class LifecycleAckConsumerTests
{
    private static OutboxMessage CreateMessage(string eventType) => new(
        Id: Guid.NewGuid(),
        AggregateType: "event",
        AggregateId: "event-1",
        EventType: eventType,
        PayloadJson: "{}",
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    [Theory]
    [InlineData(CatalogEventTypes.EventCancelled)]
    [InlineData(CatalogEventTypes.ShowCancelled)]
    [InlineData(CatalogEventTypes.EventRejected)]
    [InlineData(CatalogEventTypes.TicketTypeClosed)]
    public async Task Publish_LifecycleEvent_IsAcknowledgedInsteadOfQuarantined(string eventType)
    {
        var inbox = new InMemoryInboxRepository();
        var services = new ServiceCollection();
        services.AddSingleton<IOutboxMessageConsumer>(_ =>
            new CatalogLifecycleAcknowledgedConsumer(
                eventType, NullLogger<CatalogLifecycleAcknowledgedConsumer>.Instance));
        var publisher = new RoutingOutboxPublisher(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);
        var message = CreateMessage(eventType);

        await publisher.PublishAsync(message, CancellationToken.None);
        // Replay phải idempotent, không lỗi.
        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.True(await inbox.IsProcessedAsync(
            CatalogLifecycleAcknowledgedConsumer.ConsumerName, message.Id.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public void Consumer_ExposesEventTypeAndAckName()
    {
        var consumer = new CatalogLifecycleAcknowledgedConsumer(
            CatalogEventTypes.TicketTypeClosed, NullLogger<CatalogLifecycleAcknowledgedConsumer>.Instance);

        Assert.Equal(CatalogEventTypes.TicketTypeClosed, consumer.EventType);
        Assert.Equal("catalog:lifecycle-ack", ((IOutboxMessageConsumer)consumer).ConsumerName);
    }
}
