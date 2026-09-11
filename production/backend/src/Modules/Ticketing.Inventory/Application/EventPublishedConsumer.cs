using System.Text.Json;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.MapDefinition.Application.Abstractions;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Consumer cho "catalog.event.published" — Instantiate (ADR-010):
/// nhận EventPublishedIntegrationEvent, đọc layout từng Section qua IMapDefinitionReader,
/// sinh InventoryUnit (Seated) / InventoryBucket (GA) cho từng Show.
/// Dedup qua IInboxRepository với messageId = OutboxMessage.Id.ToString("n") (B.2).
/// </summary>
public sealed class EventPublishedConsumer(
    IMapDefinitionReader mapReader,
    IInventoryProvisioningService provisioning,
    IInboxRepository inbox,
    ILogger<EventPublishedConsumer> logger) : IOutboxMessageConsumer
{
    /// <summary>Tên consumer cho inbox dedup — unique theo module + event.</summary>
    public const string ConsumerName = "inventory:event-published";

    public string EventType => CatalogEventTypes.EventPublished;

    string IOutboxMessageConsumer.ConsumerName => ConsumerName;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var messageId = message.Id.ToString("n");

        if (await inbox.IsProcessedAsync(ConsumerName, messageId, ct))
        {
            logger.LogInformation("EventPublished message {MessageId} already processed; skipping.", message.Id);
            return;
        }

        var evt = JsonSerializer.Deserialize<EventPublishedIntegrationEvent>(message.PayloadJson)
            ?? throw new InvalidOperationException($"Cannot deserialize EventPublishedIntegrationEvent from message {message.Id}");

        foreach (var tt in evt.TicketTypes)
        {
            // F13 fix: SeatMapSectionId = null là TicketType GA/online theo đúng ngữ nghĩa
            // Catalog ("null = GA", GA vốn không có seat map thật). Trước đây nhánh này bị
            // skip -> bucket không bao giờ được provision -> mọi GA hold fail
            // InventoryUnavailable. Fix: tạo bucket trực tiếp từ Capacity của payload,
            // không đi qua MapDefinition ở nhánh này.
            if (!tt.SeatMapSectionId.HasValue)
            {
                if (tt.Capacity <= 0)
                {
                    throw new InvalidOperationException(
                        $"TicketType {tt.TicketTypeId} has no seat map and invalid Capacity={tt.Capacity}.");
                }

                var gaBucketId = await provisioning.ProvisionGaBucketAsync(
                    tt.ShowId, tt.TicketTypeId, tt.Capacity, ct);
                logger.LogInformation(
                    "Provisioned GA bucket {BucketId} for Show {ShowId} TicketType {TicketTypeId} capacity {Capacity} (no seat map).",
                    gaBucketId, tt.ShowId, tt.TicketTypeId, tt.Capacity);
                continue;
            }

            var layout = await mapReader.GetSectionLayoutAsync(tt.SeatMapSectionId.Value, ct);
            if (layout is null)
            {
                throw new InvalidOperationException(
                    $"Section {tt.SeatMapSectionId.Value} for TicketType {tt.TicketTypeId} was not found in MapDefinition.");
            }

            if (layout.Type == Ticketing.MapDefinition.Domain.SectionType.Seated)
            {
                var count = await provisioning.ProvisionSeatsAsync(tt.ShowId, tt.TicketTypeId, layout.Seats, ct);
                logger.LogInformation(
                    "Provisioned {Count} InventoryUnits for Show {ShowId} TicketType {TicketTypeId}",
                    count, tt.ShowId, tt.TicketTypeId);
            }
            else
            {
                if (layout.GaCapacity is not > 0)
                {
                    throw new InvalidOperationException(
                        $"Section {tt.SeatMapSectionId.Value} for TicketType {tt.TicketTypeId} has invalid GA capacity.");
                }

                var bucketId = await provisioning.ProvisionGaBucketAsync(
                    tt.ShowId, tt.TicketTypeId, layout.GaCapacity.Value, ct);
                logger.LogInformation(
                    "Provisioned GA bucket {BucketId} for Show {ShowId} TicketType {TicketTypeId} capacity {Capacity}",
                    bucketId, tt.ShowId, tt.TicketTypeId, layout.GaCapacity);
            }
        }

        await inbox.MarkProcessedAsync(ConsumerName, messageId, message.PayloadJson, ct);
    }
}
