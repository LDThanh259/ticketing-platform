using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

public sealed class EventPublishedCompatibilityTests
{
    [Fact]
    public async Task LegacyReservedPayloadWithoutMapVersion_IsPermanentBeforeProvisioning()
    {
        var inbox = new InMemoryInboxRepository();
        var consumer = new EventPublishedConsumer(
            null!,
            null!,
            inbox,
            NullLogger<EventPublishedConsumer>.Instance,
            new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
                .UseNpgsql("Host=127.0.0.1;Port=5433;Database=postgres;Username=postgres;Password=postgres").Options),
            null!);
        var messageId = Guid.NewGuid();
        var payload = new EventPublishedIntegrationEvent(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Legacy event",
            DateTime.UtcNow,
            DateTime.UtcNow.AddHours(1),
            "Published",
            [
                new TicketTypePayload(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    "Reserved legacy",
                    100_000,
                    10,
                    1,
                    5,
                    Guid.NewGuid(),
                    MapVersionId: null,
                    SaleStartAt: DateTime.UtcNow.AddDays(-1),
                    SaleEndAt: DateTime.UtcNow.AddDays(1)),
            ],
            DateTimeOffset.UtcNow);
        var message = new OutboxMessage(
            messageId,
            "event",
            payload.EventId.ToString(),
            CatalogEventTypes.EventPublished,
            System.Text.Json.JsonSerializer.Serialize(payload),
            DateTimeOffset.UtcNow,
            null,
            0,
            DateTimeOffset.UtcNow,
            null,
            null);

        var exception = await Assert.ThrowsAsync<OutboxPermanentException>(() =>
            consumer.HandleAsync(message, CancellationToken.None));

        Assert.Contains("no show map", exception.Message);
        Assert.False(await inbox.IsProcessedAsync(
            EventPublishedConsumer.ConsumerName, messageId.ToString("n"), CancellationToken.None));
    }
}
