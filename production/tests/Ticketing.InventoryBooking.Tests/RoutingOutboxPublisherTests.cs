using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Regression cho RoutingOutboxPublisher — đảm bảo thay FakeOutboxPublisher bằng
/// RoutingOutboxPublisher KHÔNG phá hành vi outbox của các module khác:
/// 1. Event type có consumer → dispatch đúng consumer.
/// 2. Event type KHÔNG có consumer (vd media.deleted, notification...) → fallback hành vi
///    fake cũ (log + mark inbox processed), không throw, không silent-fail khác đi.
/// 3. Consumer throw → lỗi propagate lên OutboxWorker (để worker đánh dấu failed + retry).
/// </summary>
public class RoutingOutboxPublisherTests
{
    private static OutboxMessage CreateMessage(string eventType) => new(
        Id: Guid.NewGuid(),
        AggregateType: "test",
        AggregateId: "agg-1",
        EventType: eventType,
        PayloadJson: "{}",
        OccurredAt: DateTimeOffset.UtcNow,
        PublishedAt: null,
        Attempts: 0,
        NextAttemptAt: DateTimeOffset.UtcNow,
        LeaseUntil: null,
        LastError: null);

    private sealed class RecordingConsumer(string eventType, Action<OutboxMessage> onHandle) : IOutboxMessageConsumer
    {
        public string EventType { get; } = eventType;
        public Task HandleAsync(OutboxMessage message, CancellationToken ct)
        {
            onHandle(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingConsumer : IOutboxMessageConsumer
    {
        public string EventType => "throw.event";
        public Task HandleAsync(OutboxMessage message, CancellationToken ct)
            => throw new InvalidOperationException("consumer boom");
    }

    [Fact]
    public async Task Publish_EventTypeWithConsumer_DispatchesToConsumer()
    {
        var handled = new List<OutboxMessage>();
        var consumer = new RecordingConsumer("catalog.event.published", m => handled.Add(m));
        var publisher = BuildPublisher(consumer);
        var message = CreateMessage("catalog.event.published");

        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Single(handled);
        Assert.Equal(message.Id, handled[0].Id);
    }

    [Fact]
    public async Task Publish_EventTypeWithoutConsumer_FallsBackToFakeBehavior()
    {
        var inbox = new InMemoryInboxRepository();
        // Không đăng ký consumer nào → fallback fake cũ
        var publisher = new RoutingOutboxPublisher(
            BuildScopeFactory(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        var message = CreateMessage("media.deleted");

        await publisher.PublishAsync(message, CancellationToken.None); // không throw

        // Hành vi fake cũ: mark inbox processed với consumer "fake-publisher"
        Assert.True(await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Publish_EventTypeWithoutConsumer_ReplayIsIdempotent()
    {
        var inbox = new InMemoryInboxRepository();
        var publisher = new RoutingOutboxPublisher(
            BuildScopeFactory(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        var message = CreateMessage("notification.sent");

        await publisher.PublishAsync(message, CancellationToken.None);
        await publisher.PublishAsync(message, CancellationToken.None); // lần 2 — skip

        // Không throw, và chỉ đánh dấu 1 lần (dictionary key idempotent)
        Assert.True(await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Publish_ConsumerThrows_PropagatesException()
    {
        var publisher = BuildPublisher(new ThrowingConsumer());
        var message = CreateMessage("throw.event");

        // OutboxWorker bắt exception này → MarkFailedAsync + retry. Publisher phải propagate.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(message, CancellationToken.None));
        Assert.Contains("consumer boom", ex.Message);
    }

    private static RoutingOutboxPublisher BuildPublisher(params IOutboxMessageConsumer[] consumers) =>
        new(
            BuildScopeFactory(consumers),
            new InMemoryInboxRepository(),
            NullLogger<RoutingOutboxPublisher>.Instance);

    private static IServiceScopeFactory BuildScopeFactory(params IOutboxMessageConsumer[] consumers)
    {
        var services = new ServiceCollection();
        foreach (var c in consumers)
            services.AddSingleton(c);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }
}
