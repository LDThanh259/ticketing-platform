using Ticketing.Infrastructure.Inbox;

namespace Ticketing.Infrastructure.Outbox;

/// <summary>
/// Publisher dispatch outbox message tới MỌI consumer đăng ký cho EventType
/// (một event type có thể có nhiều consumer cross-module).
/// Dedup tập trung theo (ConsumerName, messageId) qua inbox — replay sau crash
/// hoặc khi một consumer lỗi sẽ KHÔNG lặp side effect của consumer đã thành công.
/// Không consumer nào:
///   - event test/dev (prefix "demo.") → fallback fake idempotent (log + mark inbox);
///   - event khác → ném OutboxConsumerMissingException để worker retry/quarantine
///     (event không được âm thầm đánh dấu published).
/// Mỗi message dispatch trong một scope mới (consumer dùng DbContext — Scoped).
/// </summary>
public sealed class RoutingOutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IInboxRepository inbox,
    ILogger<RoutingOutboxPublisher> logger) : IOutboxPublisher
{
    /// <summary>Consumer giả cho event demo/test chưa có consumer thật.</summary>
    private const string DemoFallbackConsumer = "fake-publisher";

    public async Task PublishAsync(OutboxMessage message, CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var consumers = scope.ServiceProvider.GetServices<IOutboxMessageConsumer>()
            .Where(c => c.EventType == message.EventType)
            .ToList();

        if (consumers.Count == 0)
        {
            await HandleNoConsumerAsync(message, ct);
            return;
        }

        var messageId = message.Id.ToString("n");
        foreach (var consumer in consumers)
        {
            var claimToken = await inbox.TryClaimProcessingAsync(
                consumer.ConsumerName, messageId, TimeSpan.FromMinutes(2), ct);
            if (claimToken is not Guid token)
            {
                if (await inbox.IsProcessedAsync(consumer.ConsumerName, messageId, ct))
                {
                    logger.LogInformation(
                        "Outbox {EventType} already processed by {Consumer}; skipping.",
                        message.EventType, consumer.ConsumerName);
                    continue;
                }

                logger.LogInformation(
                    "Outbox {EventType} is currently claimed by another worker for {Consumer}; retrying this delivery later.",
                    message.EventType, consumer.ConsumerName);
                throw new InvalidOperationException($"Inbox message {consumer.ConsumerName}/{messageId} is being processed by another worker.");
            }

            logger.LogInformation(
                "Dispatching outbox {EventType} to consumer {Consumer}",
                message.EventType, consumer.ConsumerName);
            try
            {
                await consumer.HandleAsync(message, ct);
                // Atomic claim prevents concurrent consumers; domain-level idempotency
                // protects the small crash window after an external side effect.
                if (!await inbox.CompleteProcessingAsync(consumer.ConsumerName, messageId, token, null, ct))
                    throw new InvalidOperationException($"Inbox claim for {consumer.ConsumerName}/{messageId} was lost.");
            }
            catch
            {
                await inbox.ReleaseProcessingClaimAsync(consumer.ConsumerName, messageId, token, ct);
                throw;
            }
        }
    }

    private async Task HandleNoConsumerAsync(OutboxMessage message, CancellationToken ct)
    {
        if (message.EventType.StartsWith("demo.", StringComparison.Ordinal))
        {
            // Event test/dev (OutboxController, dev seeds) — giữ hành vi fake cũ: idempotent.
            var messageId = message.Id.ToString("n");
            if (await inbox.IsProcessedAsync(DemoFallbackConsumer, messageId, ct))
            {
                logger.LogInformation("Demo outbox message {MessageId} already processed; skipping.", message.Id);
                return;
            }

            logger.LogInformation(
                "Publishing demo outbox event {EventType} for {AggregateType}/{AggregateId}",
                message.EventType, message.AggregateType, message.AggregateId);
            await inbox.MarkProcessedAsync(DemoFallbackConsumer, messageId, message.PayloadJson, ct);
            return;
        }

        // Event nghiệp vụ không có consumer: không được âm thầm drop.
        logger.LogWarning(
            "No consumer registered for outbox event {EventType} (aggregate {AggregateType}/{AggregateId}); failing message for retry/quarantine.",
            message.EventType, message.AggregateType, message.AggregateId);
        throw new OutboxConsumerMissingException(message.EventType);
    }
}
