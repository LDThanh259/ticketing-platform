using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Regression cho RoutingOutboxPublisher (NEN_TANG-007):
/// 1. Event type có MỘT consumer → dispatch đúng consumer.
/// 2. Event type có NHIỀU consumer → dispatch tới TẤT CẢ (không chỉ FirstOrDefault).
/// 3. Một consumer lỗi sau consumer khác thành công → replay KHÔNG lặp side effect
///    của consumer đã thành công (inbox theo ConsumerName), consumer lỗi chạy lại.
/// 4. Event nghiệp vụ KHÔNG có consumer → throw (quarantine/retry), không âm thầm drop.
/// 5. Event demo/test ("demo.*") không có consumer → fallback fake idempotent.
/// 6. Consumer throw → lỗi propagate lên OutboxWorker (để worker MarkFailed + retry).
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

    private sealed class RecordingConsumer(string consumerName, string eventType, Action<OutboxMessage> onHandle) : IOutboxMessageConsumer
    {
        public string ConsumerName { get; } = consumerName;
        public string EventType { get; } = eventType;
        public Task HandleAsync(OutboxMessage message, CancellationToken ct)
        {
            onHandle(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingConsumer(string consumerName, string eventType) : IOutboxMessageConsumer
    {
        public string ConsumerName { get; } = consumerName;
        public string EventType { get; } = eventType;
        public Task HandleAsync(OutboxMessage message, CancellationToken ct)
            => throw new InvalidOperationException("consumer boom");
    }

    [Fact]
    public async Task Publish_EventTypeWithConsumer_DispatchesToConsumer()
    {
        var handled = new List<OutboxMessage>();
        var consumer = new RecordingConsumer("c1", "catalog.event.published", m => handled.Add(m));
        var publisher = BuildPublisher(consumer);
        var message = CreateMessage("catalog.event.published");

        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Single(handled);
        Assert.Equal(message.Id, handled[0].Id);
    }

    [Fact]
    public async Task Publish_MultipleConsumersForSameEventType_DispatchesToAll()
    {
        var handled = new List<OutboxMessage>();
        var first = new RecordingConsumer("module-a", "catalog.event.published", m => handled.Add(m));
        var second = new RecordingConsumer("module-b", "catalog.event.published", m => handled.Add(m));
        var publisher = BuildPublisher(first, second);
        var message = CreateMessage("catalog.event.published");

        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Equal(2, handled.Count);
        Assert.All(handled, m => Assert.Equal(message.Id, m.Id));
    }

    [Fact]
    public async Task Publish_OneConsumerFails_ThenReplay_SkipsSuccessfulAndRetriesFailed()
    {
        var firstHandled = 0;
        var secondHandled = 0;
        var failing = new RecordingConsumer(
            "module-b",
            "catalog.event.published",
            m =>
            {
                secondHandled++;
                if (secondHandled == 1) throw new InvalidOperationException("consumer boom");
            });
        var publisher = BuildPublisher(
            new RecordingConsumer("module-a", "catalog.event.published", _ => firstHandled++),
            failing);
        var message = CreateMessage("catalog.event.published");

        // Lần 1: module-a thành công, module-b lỗi → exception propagate.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(message, CancellationToken.None));
        Assert.Equal(1, firstHandled);
        Assert.Equal(1, secondHandled);

        // Replay (worker retry): module-a bị skip qua inbox, module-b chạy lại.
        await publisher.PublishAsync(message, CancellationToken.None);
        Assert.Equal(1, firstHandled); // không lặp side effect
        Assert.Equal(2, secondHandled);
    }

    [Fact]
    public async Task Publish_BusinessEventWithoutConsumer_FailsForQuarantine()
    {
        var inbox = new InMemoryInboxRepository();
        var publisher = new RoutingOutboxPublisher(
            BuildScopeFactory(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        var message = CreateMessage("media.deleted");

        var ex = await Assert.ThrowsAsync<OutboxConsumerMissingException>(
            () => publisher.PublishAsync(message, CancellationToken.None));
        Assert.Contains("media.deleted", ex.Message);

        // Không được đánh dấu published/processed âm thầm.
        Assert.False(await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Publish_DemoEventWithoutConsumer_FallsBackToFake_AndReplayIsIdempotent()
    {
        var inbox = new InMemoryInboxRepository();
        var publisher = new RoutingOutboxPublisher(
            BuildScopeFactory(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);

        var message = CreateMessage("demo.created");

        await publisher.PublishAsync(message, CancellationToken.None);
        await publisher.PublishAsync(message, CancellationToken.None); // lần 2 — skip

        Assert.True(await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), CancellationToken.None));
    }

    [Fact]
    public async Task Publish_ConsumerThrows_PropagatesException()
    {
        var publisher = BuildPublisher(new ThrowingConsumer("c-throw", "throw.event"));
        var message = CreateMessage("throw.event");

        // OutboxWorker bắt exception này → MarkFailedAsync + retry. Publisher phải propagate.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(message, CancellationToken.None));
        Assert.Contains("consumer boom", ex.Message);
    }

    [Fact]
    public async Task Publish_IdentityEmailReplay_SkipsAlreadyProcessedConsumer()
    {
        var handled = 0;
        var consumer = new RecordingConsumer(
            "notification:identity-email-confirmation",
            "identity.email_confirmation_requested",
            _ => handled++);
        var publisher = BuildPublisher(consumer);
        var message = CreateMessage("identity.email_confirmation_requested");

        await publisher.PublishAsync(message, CancellationToken.None);
        await publisher.PublishAsync(message, CancellationToken.None);

        Assert.Equal(1, handled);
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
