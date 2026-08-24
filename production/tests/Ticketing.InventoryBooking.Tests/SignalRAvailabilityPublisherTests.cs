using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Inventory.Api.Hubs;
using Ticketing.Inventory.Realtime;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Unit test SignalRAvailabilityPublisher với fake IHubContext (đề án §7):
/// - gửi đúng group cho từng show;
/// - batch nhiều change cùng show thành MỘT message;
/// - không gửi khi danh sách rỗng;
/// - giữ đúng Version / AvailableCount / TargetType;
/// - lỗi gửi không ném ra ngoài (best-effort — không làm chết listener);
/// - sequence monotonic theo show trên từng publisher instance.
/// </summary>
public class SignalRAvailabilityPublisherTests
{
    private static AvailabilityChangedPayload Payload(Guid showId, Guid targetId, int? available = null, long version = 1) =>
        new(showId, "Seat", targetId, "Held", available, version);

    private static SignalRAvailabilityPublisher CreatePublisher(FakeAvailabilityHubClients clients) =>
        new(new FakeHubContext(clients), NullLogger<SignalRAvailabilityPublisher>.Instance);

    [Fact]
    public async Task Publish_GroupsByShow_EachShowReceivesOwnChanges()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();

        await publisher.PublishAsync(
        [
            Payload(showA, Guid.NewGuid()),
            Payload(showB, Guid.NewGuid()),
            Payload(showA, Guid.NewGuid())
        ]);

        var batchA = Assert.Single(clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showA)].Batches);
        Assert.Equal(2, batchA.Changes.Count);

        var batchB = Assert.Single(clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showB)].Batches);
        Assert.Single(batchB.Changes);
    }

    [Fact]
    public async Task Publish_MultipleChangesSameShow_SingleBatchMessage()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);
        var showId = Guid.NewGuid();

        await publisher.PublishAsync(
        [
            Payload(showId, Guid.NewGuid()),
            Payload(showId, Guid.NewGuid()),
            Payload(showId, Guid.NewGuid())
        ]);

        var batch = Assert.Single(clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showId)].Batches);
        Assert.Equal(3, batch.Changes.Count);
    }

    [Fact]
    public async Task Publish_EmptyList_NothingSent()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);

        await publisher.PublishAsync([]);

        Assert.Empty(clients.GroupClients);
        Assert.Empty(clients.AnyClient.Batches);
    }

    [Fact]
    public async Task Publish_PreservesVersion_AvailableCount_TargetType()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);
        var showId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var bucketPayload = new AvailabilityChangedPayload(showId, "Bucket", targetId, "Sold", 42, 7);

        await publisher.PublishAsync([bucketPayload]);

        var change = Assert.Single(
            Assert.Single(clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showId)].Batches).Changes);
        Assert.Equal("Bucket", change.TargetType);
        Assert.Equal(targetId, change.TargetId);
        Assert.Equal("Sold", change.NewStatus);
        Assert.Equal(42, change.AvailableCount);
        Assert.Equal(7L, change.Version);
    }

    [Fact]
    public async Task Publish_SequenceIsMonotonicPerShow_PerPublisherInstance()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);
        var showId = Guid.NewGuid();

        await publisher.PublishAsync([Payload(showId, Guid.NewGuid())]);
        await publisher.PublishAsync([Payload(showId, Guid.NewGuid())]);
        await publisher.PublishAsync([Payload(showId, Guid.NewGuid())]);

        var batches = clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showId)].Batches;
        Assert.Equal([1L, 2L, 3L], batches.Select(b => b.Sequence));

        // Publisher instance khác (instance API khác) bắt đầu lại từ 1 — sequence chỉ có
        // ý nghĩa trong phạm vi một logical publisher (đề án §4).
        var otherClients = new FakeAvailabilityHubClients();
        var otherPublisher = CreatePublisher(otherClients);
        await otherPublisher.PublishAsync([Payload(showId, Guid.NewGuid())]);
        Assert.Equal(1L,
            otherClients.GroupClients[SignalRAvailabilityPublisher.GroupName(showId)].Batches.Single().Sequence);
    }

    [Fact]
    public async Task Publish_BatchOverMaxSize_IsChunkedIntoMultipleMessages()
    {
        var clients = new FakeAvailabilityHubClients();
        var publisher = CreatePublisher(clients);
        var showId = Guid.NewGuid();
        var changes = Enumerable.Range(0, SignalRAvailabilityPublisher.MaxChangesPerMessage + 10)
            .Select(_ => Payload(showId, Guid.NewGuid()))
            .ToList();

        await publisher.PublishAsync(changes);

        var batches = clients.GroupClients[SignalRAvailabilityPublisher.GroupName(showId)].Batches;
        Assert.Equal(2, batches.Count);
        Assert.Equal(SignalRAvailabilityPublisher.MaxChangesPerMessage, batches[0].Changes.Count);
        Assert.Equal(10, batches[1].Changes.Count);
        Assert.NotEqual(batches[0].Sequence, batches[1].Sequence);
    }

    [Fact]
    public async Task Publish_ClientSendThrows_DoesNotThrowOutOfPublisher()
    {
        var clients = new FakeAvailabilityHubClients();
        clients.GroupClients.Clear(); // bỏ tag sẵn
        var throwingContext = new ThrowingHubContext();
        var publisher = new SignalRAvailabilityPublisher(
            throwingContext, NullLogger<SignalRAvailabilityPublisher>.Instance);

        // Lỗi gửi phải được nuốt (log) — publisher best-effort, không ném ra làm chết listener.
        var exception = await Record.ExceptionAsync(() =>
            publisher.PublishAsync([Payload(Guid.NewGuid(), Guid.NewGuid())]));
        Assert.Null(exception);
    }

    [Theory]
    [InlineData("availability:show:{0:N}")]
    public void GroupName_UsesNormalizedGuidWithoutDashes(string pattern)
    {
        var showId = Guid.Parse("0123456789abcdef0123456789abcdef");
        Assert.Equal(string.Format(pattern, showId), SignalRAvailabilityPublisher.GroupName(showId));
    }
}
