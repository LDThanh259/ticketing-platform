using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OutboxRepositoryTests
{
    [Fact]
    public async Task WritePublish_AndDuplicatePublish_AreIdempotent()
    {
        var outbox = new InMemoryOutboxRepository();
        var inbox = new InMemoryInboxRepository();
        var publisher = new FakeOutboxPublisher(NullLogger<FakeOutboxPublisher>.Instance, inbox);

        await outbox.WriteAsync("demo", "agg-1", "demo.created", new { ok = true });
        Assert.Equal(1, await outbox.GetBacklogCountAsync());

        var pending = await outbox.ClaimPendingAsync(10);
        Assert.Single(pending);

        await publisher.PublishAsync(pending[0]);
        await outbox.MarkPublishedAsync(pending[0].Id);
        Assert.Equal(0, await outbox.GetBacklogCountAsync());

        // Re-delivery must be idempotent via inbox.
        await publisher.PublishAsync(pending[0]);
        Assert.True(await inbox.IsProcessedAsync("fake-publisher", pending[0].Id.ToString("n")));
    }

    [Fact]
    public async Task FailedPublish_SchedulesRetry_AndKeepsBacklog()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-2", "demo.failed", new { ok = false });

        var pending = await outbox.ClaimPendingAsync(1);
        Assert.Single(pending);

        var next = DateTimeOffset.UtcNow.AddSeconds(5);
        await outbox.MarkFailedAsync(pending[0].Id, "boom", next);

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
        var stillPending = await outbox.ClaimPendingAsync(10);
        Assert.Empty(stillPending);
    }
}
