using System.Threading.Channels;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Realtime;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 5 — unit test InMemoryAvailabilityBroadcaster (không cần DB):
/// subscribe → broadcast → nhận đúng payload theo ShowId; unsubscribe → không nhận nữa.
/// </summary>
public class AvailabilityBroadcasterTests
{
    private static AvailabilityChangedPayload Payload(Guid showId, string targetType, Guid targetId) =>
        new(showId, targetType, targetId, "Held", null, 1);

    private static async Task<T> ReadWithTimeout<T>(ChannelReader<T> reader, int ms = 5000)
    {
        using var cts = new CancellationTokenSource(ms);
        return await reader.ReadAsync(cts.Token);
    }

    [Fact]
    public async Task Broadcast_SubscribedReader_ReceivesPayload()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);
        var payload = Payload(showId, "Seat", Guid.NewGuid());

        broadcaster.Broadcast([payload]);

        var received = await ReadWithTimeout(reader);
        Assert.Equal(payload.TargetId, received.TargetId);
        Assert.Equal(payload.NewStatus, received.NewStatus);
    }

    [Fact]
    public async Task Broadcast_DifferentShow_NotDeliveredToOtherSubscriber()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();
        var readerA = broadcaster.Subscribe(showA);

        broadcaster.Broadcast([Payload(showB, "Seat", Guid.NewGuid())]);

        using var cts = new CancellationTokenSource(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await readerA.ReadAsync(cts.Token);
        });
    }

    [Fact]
    public async Task Unsubscribe_AfterUnsubscribe_NoLongerReceives()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);
        broadcaster.Unsubscribe(showId, reader);

        // Unsubscribe → channel bị TryComplete → ReadAsync throw ChannelClosedException
        // (SSE endpoint dùng ReadAllAsync sẽ kết thúc stream — hành vi đúng).
        await Assert.ThrowsAnyAsync<ChannelClosedException>(async () =>
        {
            await reader.ReadAsync(CancellationToken.None);
        });
    }

    [Fact]
    public async Task Broadcast_MultiplePayloadsSameShow_DeliversAllInOrder()
    {
        var broadcaster = new InMemoryAvailabilityBroadcaster();
        var showId = Guid.NewGuid();
        var reader = broadcaster.Subscribe(showId);
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();

        broadcaster.Broadcast([Payload(showId, "Seat", id1), Payload(showId, "Seat", id2)]);

        var first = await ReadWithTimeout(reader);
        var second = await ReadWithTimeout(reader);
        Assert.Equal(id1, first.TargetId);
        Assert.Equal(id2, second.TargetId);
    }
}