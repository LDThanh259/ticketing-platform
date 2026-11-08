using System.Text.Json;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Core.Contracts.MapDefinition;
using Ticketing.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Consumer cho "catalog.event.published" — Instantiate (ADR-010):
/// nhận EventPublishedIntegrationEvent, đọc layout từng Section qua IMapVersionReader,
/// sinh InventoryUnit (Seated) / InventoryBucket (GA) cho từng Show.
/// Dedup qua IInboxRepository với messageId = OutboxMessage.Id.ToString("n") (B.2).
/// LƯU Ý replay: payload không mang trạng thái show/ticket, nên message đã phát từ trước
/// không lọc được suất đã hủy hay vé đã đóng. Muốn replay phải dựng lại payload từ dữ liệu
/// Catalog hiện hành — không reprocess thẳng message cũ.
/// </summary>
public sealed class EventPublishedConsumer(
    IMapVersionReader mapVersions,
    IInventoryProvisioningService provisioning,
    IInboxRepository inbox,
    ILogger<EventPublishedConsumer> logger,
    InventoryDbContext database) : IOutboxMessageConsumer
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

        EventPublishedIntegrationEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<EventPublishedIntegrationEvent>(message.PayloadJson);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            throw new OutboxPermanentException(
                $"Cannot deserialize EventPublishedIntegrationEvent from message {message.Id}.", ex);
        }

        if (evt is null)
            throw new OutboxPermanentException($"Cannot deserialize EventPublishedIntegrationEvent from message {message.Id}.");
        ValidateLegacyCompatibility(evt);
        var mapCache = new Dictionary<Guid, VenueMapDto?>();
        var validated = new List<(TicketTypePayload Ticket, MapSectionLayout? Layout)>();
        var ticketIds = new HashSet<Guid>();
        var allocatedSeatIdsByShow = new Dictionary<Guid, HashSet<Guid>>();
        var allocatedGaCapacityBySection = new Dictionary<(Guid ShowId, Guid SectionId), long>();

        // Validate the complete message before provisioning anything. A later
        // invalid ticket must not leave an earlier ticket partially applied.
        foreach (var tt in evt.TicketTypes)
        {
            if (!ticketIds.Add(tt.TicketTypeId))
                throw new OutboxPermanentException($"EventPublished payload contains duplicate TicketTypeId {tt.TicketTypeId}.");

            if (!tt.SeatMapSectionId.HasValue)
            {
                if (tt.SeatDefinitionIds is { Count: > 0 })
                    throw new OutboxPermanentException(
                        $"TicketType {tt.TicketTypeId} allocates seats but has no seat-map section.");
                if (tt.Capacity <= 0)
                {
                    throw new OutboxPermanentException(
                        $"TicketType {tt.TicketTypeId} has no seat map and invalid Capacity={tt.Capacity}.");
                }

                validated.Add((tt, null));
                continue;
            }

            if (tt.MapVersionId is not { } mapVersionId || mapVersionId == Guid.Empty)
            {
                throw new OutboxPermanentException(
                    $"TicketType {tt.TicketTypeId} has a seat map but no immutable map version.");
            }

            if (!mapCache.TryGetValue(mapVersionId, out var map))
            {
                map = await mapVersions.GetMapAsync(mapVersionId, ct);
                mapCache[mapVersionId] = map;
            }

            if (map is null)
            {
                throw new OutboxPermanentException(
                    $"Map version {mapVersionId} for TicketType {tt.TicketTypeId} was not found or is invalid.");
            }

            var layout = map.GetSectionLayout(tt.SeatMapSectionId.Value);
            if (layout is null)
            {
                throw new OutboxPermanentException(
                    $"Section {tt.SeatMapSectionId.Value} for TicketType {tt.TicketTypeId} was not found in MapDefinition.");
            }

            if (layout.Type == MapSectionType.Seated)
            {
                var activeSeatIds = layout.Seats.Select(seat => seat.SeatDefinitionId).ToHashSet();
                IReadOnlyList<MapSeatLayout> allocatedSeats;
                if (tt.SeatDefinitionIds is { } requestedSeatIds)
                {
                    var requestedSet = requestedSeatIds.ToHashSet();
                    if (requestedSeatIds.Count == 0
                        || requestedSet.Count != requestedSeatIds.Count
                        || requestedSeatIds.Count != tt.Capacity
                        || requestedSeatIds.Any(id => !activeSeatIds.Contains(id)))
                    {
                        throw new OutboxPermanentException(
                            $"TicketType {tt.TicketTypeId} allocation must contain exactly Capacity active seats from section {tt.SeatMapSectionId}.");
                    }

                    allocatedSeats = layout.Seats.Where(seat => requestedSet.Contains(seat.SeatDefinitionId)).ToArray();
                }
                else
                {
                    if (tt.Capacity <= 0 || layout.Seats.Count != tt.Capacity)
                        throw new OutboxPermanentException(
                            $"Legacy TicketType {tt.TicketTypeId} must reserve the complete active seat count in section {tt.SeatMapSectionId}.");
                    allocatedSeats = layout.Seats;
                }

                if (!allocatedSeatIdsByShow.TryGetValue(tt.ShowId, out var showSeatIds))
                    allocatedSeatIdsByShow[tt.ShowId] = showSeatIds = [];
                if (allocatedSeats.Any(seat => !showSeatIds.Add(seat.SeatDefinitionId)))
                    throw new OutboxPermanentException(
                        $"Show {tt.ShowId} allocates the same physical seat to more than one ticket type.");

                layout = layout with { Seats = allocatedSeats };
            }
            else if (tt.SeatDefinitionIds is { Count: > 0 }
                || tt.Capacity <= 0
                || (layout.GaCapacity is { } singleGaLimit && singleGaLimit > 0 && tt.Capacity > singleGaLimit))
            {
                throw new OutboxPermanentException(
                    $"Section {tt.SeatMapSectionId.Value} for TicketType {tt.TicketTypeId} has invalid GA capacity.");
            }
            else
            {
                var key = (tt.ShowId, tt.SeatMapSectionId.Value);
                allocatedGaCapacityBySection.TryGetValue(key, out var allocatedCapacity);
                allocatedCapacity += tt.Capacity;
                if (layout.GaCapacity is { } totalGaLimit && totalGaLimit > 0 && allocatedCapacity > totalGaLimit)
                    throw new OutboxPermanentException(
                        $"GA ticket types exceed section {tt.SeatMapSectionId.Value} capacity for show {tt.ShowId}.");
                allocatedGaCapacityBySection[key] = allocatedCapacity;
            }

            validated.Add((tt, layout));
        }

        // PostgreSQL provisioning is one transaction: a failed later ticket
        // cannot leave half a show sellable.
        IDbContextTransaction? transaction = null;
        if (database.Database.IsRelational())
            transaction = await database.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var (tt, layout) in validated)
            {
                // F13 fix: SeatMapSectionId = null là TicketType GA/online theo đúng ngữ nghĩa
                // Catalog ("null = GA", GA vốn không có seat map thật). Trước đây nhánh này bị
                // skip -> bucket không bao giờ được provision -> mọi GA hold fail
                // InventoryUnavailable. Fix: tạo bucket trực tiếp từ Capacity của payload,
                // không đi qua MapDefinition ở nhánh này.
                if (!tt.SeatMapSectionId.HasValue)
                {
                    var gaBucketId = await provisioning.ProvisionGaBucketAsync(
                        tt.ShowId, tt.TicketTypeId, tt.Capacity, ct);
                    logger.LogInformation(
                        "Provisioned GA bucket {BucketId} for Show {ShowId} TicketType {TicketTypeId} capacity {Capacity} (no seat map).",
                        gaBucketId, tt.ShowId, tt.TicketTypeId, tt.Capacity);
                    continue;
                }

                if (layout!.Type == MapSectionType.Seated)
                {
                    var count = await provisioning.ProvisionSeatsAsync(tt.ShowId, tt.TicketTypeId, layout.Seats, ct);
                    logger.LogInformation(
                        "Provisioned {Count} InventoryUnits for Show {ShowId} TicketType {TicketTypeId}",
                        count, tt.ShowId, tt.TicketTypeId);
                }
                else
                {
                    // The ticket capacity is the sellable allocation. The snapshot
                    // section capacity is only the upper bound for this validation.
                    var bucketId = await provisioning.ProvisionGaBucketAsync(
                        tt.ShowId, tt.TicketTypeId, tt.Capacity, ct);
                    logger.LogInformation(
                        "Provisioned GA bucket {BucketId} for Show {ShowId} TicketType {TicketTypeId} capacity {Capacity}",
                        bucketId, tt.ShowId, tt.TicketTypeId, tt.Capacity);
                }
            }

            // The inventory changes and inbox acknowledgement commit together. A crash
            // cannot leave provisioned inventory without a processed inbox row (or vice versa).
            if (transaction is not null)
            {
                await inbox.MarkProcessedAsync(ConsumerName, messageId, message.PayloadJson,
                    (NpgsqlConnection)database.Database.GetDbConnection(),
                    (NpgsqlTransaction)transaction.GetDbTransaction(), ct);
                await transaction.CommitAsync(ct);
            }
            else
            {
                await inbox.MarkProcessedAsync(ConsumerName, messageId, message.PayloadJson, ct);
            }
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }

    }

    private static void ValidateLegacyCompatibility(EventPublishedIntegrationEvent evt)
    {
        if (evt.TicketTypes is null)
            throw new OutboxPermanentException("EventPublished payload has no ticketTypes collection.");

        foreach (var ticketType in evt.TicketTypes)
        {
            if (ticketType is null)
                throw new OutboxPermanentException("EventPublished payload contains a null ticket type.");

            if (ticketType.SeatMapSectionId is { } sectionId
                && (ticketType.MapVersionId is not { } mapVersionId || mapVersionId == Guid.Empty))
            {
                throw new OutboxPermanentException(
                    $"Legacy EventPublished payload has section {sectionId} but no immutable map version; republish or backfill the payload before replay.");
            }
        }
    }
}
