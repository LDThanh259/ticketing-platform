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
                    logger.LogWarning(
                        "TicketType {TicketTypeId} has no seat map and Capacity={Capacity}; skipping provisioning.",
                        tt.TicketTypeId, tt.Capacity);
                    continue;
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
                // Section không tồn tại là bất thường — log warning, bỏ qua TicketType này
                logger.LogWarning(
                    "Section {SectionId} for TicketType {TicketTypeId} not found in MapDefinition; skipping.",
                    tt.SeatMapSectionId.Value, tt.TicketTypeId);
                continue;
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
                var bucketId = await provisioning.ProvisionGaBucketAsync(
                    tt.ShowId, tt.TicketTypeId, layout.GaCapacity ?? 0, ct);
                logger.LogInformation(
                    "Provisioned GA bucket {BucketId} for Show {ShowId} TicketType {TicketTypeId} capacity {Capacity}",
                    bucketId, tt.ShowId, tt.TicketTypeId, layout.GaCapacity);
            }
        }

        await inbox.MarkProcessedAsync(ConsumerName, messageId, message.PayloadJson, ct);
    }
}
