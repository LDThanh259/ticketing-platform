using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Api;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OutboxWorkerTests
{
    [Fact]
    public async Task MaxAttempts_QuarantinesInsteadOfSchedulingAnotherRetry()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("event", "event-1", "catalog.event.published", new { ok = false });
        var worker = new OutboxWorker(
            Configuration(new Dictionary<string, string?> { ["Outbox:MaxAttempts"] = "1" }),
            outbox,
            new ThrowingOutboxPublisher(new InvalidOperationException("boom")),
            NullLogger<OutboxWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
        Assert.Equal(1, await outbox.GetQuarantinedCountAsync());
        Assert.Empty(await outbox.ClaimPendingAsync(1));
    }

    [Fact]
    public async Task PermanentPayloadFailure_QuarantinesImmediately()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("event", "event-legacy", "catalog.event.published", new { legacy = true });
        var worker = new OutboxWorker(
            Configuration(new Dictionary<string, string?> { ["Outbox:MaxAttempts"] = "8" }),
            outbox,
            new ThrowingOutboxPublisher(new OutboxPermanentException("missing MapVersionId")),
            NullLogger<OutboxWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
        Assert.Equal(1, await outbox.GetQuarantinedCountAsync());
        Assert.Empty(await outbox.ClaimPendingAsync(1));
    }

    [Fact]
    public async Task ConsumerCancellationBeforeWorkerStops_IsRetried()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("event", "event-timeout", "catalog.event.published", new { timeout = true });
        var worker = new OutboxWorker(
            Configuration(new Dictionary<string, string?> { ["Outbox:MaxAttempts"] = "8" }),
            outbox,
            new ThrowingOutboxPublisher(new OperationCanceledException("consumer timeout")),
            NullLogger<OutboxWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await outbox.GetBacklogCountAsync());
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class ThrowingOutboxPublisher(Exception exception) : IOutboxPublisher
    {
        public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default)
            => Task.FromException(exception);
    }
}
