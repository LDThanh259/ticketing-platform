using Ticketing.Infrastructure.Inbox;

namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// Publisher dispatch outbox message tới consumer đã đăng ký (theo EventType).
/// Thay thế FakeOutboxPublisher: nếu có consumer cho event type → gọi;
/// nếu không → fallback hành vi fake cũ (log + đánh dấu inbox processed).
/// Mỗi message resolve consumer trong scope mới (consumer dùng DbContext — Scoped).
/// </summary>
public sealed class RoutingOutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IInboxRepository inbox,
    ILogger<RoutingOutboxPublisher> logger) : IOutboxPublisher
{
    public async Task PublishAsync(OutboxMessage message, CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var consumers = scope.ServiceProvider.GetServices<IOutboxMessageConsumer>();

        var consumer = consumers.FirstOrDefault(c => c.EventType == message.EventType);
        if (consumer is not null)
        {
            logger.LogInformation(
                "Dispatching outbox {EventType} to consumer {Consumer}",
                message.EventType, consumer.GetType().Name);
            await consumer.HandleAsync(message, ct);
            return;
        }

        // Fallback: không consumer nào — hành vi fake cũ (idempotent, chỉ log + đánh dấu)
        var alreadyProcessed = await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), ct);
        if (alreadyProcessed)
        {
            logger.LogInformation("Outbox message {MessageId} already processed; skipping.", message.Id);
            return;
        }

        logger.LogInformation(
            "Publishing fake outbox event {EventType} for {AggregateType}/{AggregateId}",
            message.EventType, message.AggregateType, message.AggregateId);

        await inbox.MarkProcessedAsync("fake-publisher", message.Id.ToString("n"), message.PayloadJson, ct);
    }
}