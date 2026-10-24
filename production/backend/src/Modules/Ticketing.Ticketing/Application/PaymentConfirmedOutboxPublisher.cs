using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.RabbitMq;

namespace Ticketing.Ticketing.Application;

public sealed record TicketIssuanceEnvelope(
    [property: JsonPropertyName("messageId")] string MessageId,
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("occurredAt")] DateTimeOffset OccurredAt,
    [property: JsonPropertyName("aggregateId")] string AggregateId,
    [property: JsonPropertyName("orderId")] Guid OrderId,
    [property: JsonPropertyName("payload")] JsonElement Payload);

/// <summary>Publishes the transactional payment outbox event to the dedicated ticket queue.</summary>
public sealed class PaymentConfirmedOutboxPublisher(
    IRabbitMqMessagePublisher publisher,
    IOptions<TicketIssuanceRabbitOptions> options,
    ILogger<PaymentConfirmedOutboxPublisher> logger) : IOutboxMessageConsumer
{
    public const string EventTypeName = "payment.confirmed";
    public const string ConsumerNameValue = "rabbitmq:ticket-issuance";
    private static readonly Meter Meter = new("Ticketing.Ticketing.Issuance");
    private static readonly Counter<long> Published = Meter.CreateCounter<long>("ticket_issuance_publish_total");
    private static readonly Counter<long> PublishFailures = Meter.CreateCounter<long>("ticket_issuance_publish_failures_total");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public string EventType => EventTypeName;
    public string ConsumerName => ConsumerNameValue;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        PaymentConfirmedEvent? payment;
        JsonDocument payload;
        try
        {
            payload = JsonDocument.Parse(message.PayloadJson);
            payment = payload.RootElement.Deserialize<PaymentConfirmedEvent>(JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            throw new OutboxPermanentException($"Invalid payment.confirmed payload for outbox message {message.Id}.", ex);
        }

        using (payload)
        {
            if (message.EventType != EventTypeName || payment?.OrderId is not Guid orderId || orderId == Guid.Empty)
                throw new OutboxPermanentException($"payment.confirmed message {message.Id} has no usable orderId.");

            var envelope = new TicketIssuanceEnvelope(
                message.Id.ToString("N"), message.EventType, 1, message.OccurredAt,
                message.AggregateId, orderId, payload.RootElement.Clone());
            bool published;
            try
            {
                published = await publisher.PublishAsync(options.Value.Queue, envelope.MessageId, envelope, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                PublishFailures.Add(1);
                throw;
            }

            if (!published)
            {
                PublishFailures.Add(1);
                throw new IOException($"RabbitMQ publish failed for ticket issuance message {envelope.MessageId}.");
            }

            Published.Add(1);
            logger.LogInformation(
                "Published {EventType} message {MessageId} for order {OrderId} as consumer {ConsumerName} to queue {Queue}.",
                envelope.EventType, envelope.MessageId, orderId, ConsumerName, options.Value.Queue);
        }
    }
}
