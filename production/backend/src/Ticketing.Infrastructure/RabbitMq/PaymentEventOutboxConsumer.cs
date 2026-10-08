using System.Text.Json;
using System.Text.Json.Serialization;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Infrastructure.RabbitMq;

/// <summary>
/// Copies selected payment outbox events to RabbitMQ. RoutingOutboxPublisher's inbox
/// records successful local consumers before this consumer runs, so a broker retry
/// does not repeat ticketing or notification side effects.
/// </summary>
public sealed class PaymentEventOutboxConsumer(
    IRabbitMqMessagePublisher publisher,
    string eventType) : IOutboxMessageConsumer
{
    public const string QueueName = "ticketing.payment.events";
    public const string ConsumerName = "rabbitmq:payment-events";
    public const string PaymentConfirmed = "payment.confirmed";
    public const string PaymentRefunded = "payment.refunded";
    public const string PaymentLateSuccessRefundPending = "payment.late_success_refund_pending";

    public string EventType { get; } = eventType;

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(message.PayloadJson);
        var messageId = message.Id.ToString("N");
        var envelope = new PaymentEventEnvelope(
            messageId,
            message.EventType,
            message.AggregateType,
            message.AggregateId,
            message.OccurredAt,
            payload.RootElement.Clone());

        if (!await publisher.PublishAsync(QueueName, messageId, envelope, ct))
            throw new InvalidOperationException(
                $"RabbitMQ publish failed for outbox message {messageId} ({message.EventType}).");
    }
}

public sealed record PaymentEventEnvelope(
    [property: JsonPropertyName("messageId")] string MessageId,
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("aggregateType")] string AggregateType,
    [property: JsonPropertyName("aggregateId")] string AggregateId,
    [property: JsonPropertyName("occurredAt")] DateTimeOffset OccurredAt,
    [property: JsonPropertyName("data")] JsonElement Data);
