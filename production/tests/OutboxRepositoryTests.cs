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
    public async Task Quarantine_RemainsVisibleInBacklogButCannotBeClaimed()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-quarantine", "demo.legacy", new { ok = false });

        var claimed = Assert.Single(await outbox.ClaimPendingAsync(1));
        await outbox.QuarantineAsync(claimed.Id, claimed.Attempts, "legacy payload is incompatible");

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
        Assert.Equal(1, await outbox.GetQuarantinedCountAsync());
        Assert.Empty(await outbox.ClaimPendingAsync(1));
    }

    [Fact]
    public async Task LateSuccess_CanClearQuarantine()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-late", "demo.late", new { ok = true });
        var claimed = Assert.Single(await outbox.ClaimPendingAsync(1));
        await outbox.QuarantineAsync(claimed.Id, claimed.Attempts, "late failure");
        await outbox.MarkPublishedAsync(claimed.Id);

        Assert.Equal(0, await outbox.GetBacklogCountAsync());
    }

    [Fact]
    public async Task StaleFailure_DoesNotReleaseNewerLease()
    {
        var now = DateTimeOffset.UtcNow;
        var outbox = new InMemoryOutboxRepository(TimeSpan.FromMinutes(5), () => now);
        await outbox.WriteAsync("demo", "agg-stale", "demo.stale", new { ok = false });
        var first = Assert.Single(await outbox.ClaimPendingAsync(1));

        now = now.AddMinutes(6);
        var second = Assert.Single(await outbox.ClaimPendingAsync(1));
        await outbox.MarkFailedAsync(second.Id, first.Attempts, "stale failure", now.AddHours(1));

        Assert.Empty(await outbox.ClaimPendingAsync(1));
    }

    [Fact]
    public async Task FailedPublish_SchedulesRetry_AndKeepsBacklog()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-2", "demo.failed", new { ok = false });

        var pending = await outbox.ClaimPendingAsync(1);
        Assert.Single(pending);

        var next = DateTimeOffset.UtcNow.AddSeconds(5);
        await outbox.MarkFailedAsync(pending[0].Id, pending[0].Attempts, "boom", next);

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
        var stillPending = await outbox.ClaimPendingAsync(10);
        Assert.Empty(stillPending);
    }
}
