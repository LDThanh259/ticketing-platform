using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OutboxRetentionTests
{
    [Fact]
    public void InvalidRetentionPeriod_IsRejectedInsteadOfDeletingRecentEvents()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Outbox:Retention:Enabled"] = "true", ["Outbox:Retention:PublishedDays"] = "0" }).Build();
        Assert.Throws<InvalidOperationException>(() => new OutboxRetentionWorker(config,
            new InMemoryOutboxRepository(), NullLogger<OutboxRetentionWorker>.Instance));
    }

    [Fact]
    public async Task Retention_IsDisabledByDefault_AndOnlyDeletesOldPublishedRowsInBoundedBatches()
    {
        var now = DateTimeOffset.UtcNow.AddDays(-40);
        var repository = new InMemoryOutboxRepository(TimeSpan.FromMinutes(1), () => now);
        for (var i = 0; i < 3; i++)
        {
            await repository.WriteAsync("test", "old", "test.old", new { });
            var message = Assert.Single(await repository.ClaimPendingAsync(1));
            await repository.MarkPublishedAsync(message.Id);
        }
        await repository.WriteAsync("test", "quarantine", "test.failed", new { });
        var quarantined = Assert.Single(await repository.ClaimPendingAsync(1));
        await repository.QuarantineAsync(quarantined.Id, "bad payload");
        await repository.WriteAsync("test", "pending", "test.pending", new { });
        var disabled = new OutboxRetentionWorker(new ConfigurationBuilder().Build(), repository, NullLogger<OutboxRetentionWorker>.Instance);
        Assert.Equal(0, await disabled.RunOnceAsync());
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Outbox:Retention:Enabled"] = "true", ["Outbox:Retention:BatchSize"] = "1", ["Outbox:Retention:MaxBatchesPerRun"] = "2"
        }).Build();
        var worker = new OutboxRetentionWorker(config, repository, NullLogger<OutboxRetentionWorker>.Instance);
        Assert.Equal(2, await worker.RunOnceAsync());
        now = DateTimeOffset.UtcNow;
        await repository.WriteAsync("test", "new", "test.new", new { });
        var pending = await repository.ClaimPendingAsync(10);
        await repository.MarkPublishedAsync(pending.Single(m => m.EventType == "test.new").Id);
        Assert.Equal(1, await worker.RunOnceAsync());
        Assert.Equal(2, await repository.GetBacklogCountAsync());
        Assert.Equal(1, await repository.GetQuarantinedCountAsync());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.RunOnceAsync(cancelled.Token));
    }

    [PostgresFact]
    public async Task PostgresRetention_PreservesPendingRetryLeasedQuarantinedAndDismissedRows()
    {
        var schema = "retention_test_" + Guid.NewGuid().ToString("n");
        await using var admin = new NpgsqlConnection(PaymentPostgresFixture.Resolve());
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve()) { SearchPath = schema }.ConnectionString;
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var seed = new NpgsqlCommand("""
                CREATE TABLE outbox_messages (id uuid PRIMARY KEY, published_at timestamptz, quarantined_at timestamptz, lease_until timestamptz, dismissed_at timestamptz);
                INSERT INTO outbox_messages VALUES
                  (gen_random_uuid(), now()-interval '40 days', NULL, NULL, NULL),
                  (gen_random_uuid(), now()-interval '40 days', NULL, NULL, NULL),
                  (gen_random_uuid(), now()-interval '1 day', NULL, NULL, NULL),
                  (gen_random_uuid(), NULL, NULL, NULL, NULL),
                  (gen_random_uuid(), NULL, now()-interval '40 days', NULL, NULL),
                  (gen_random_uuid(), now()-interval '40 days', NULL, now()+interval '1 minute', NULL),
                  (gen_random_uuid(), now()-interval '40 days', NULL, NULL, now());
                """, connection);
            await seed.ExecuteNonQueryAsync();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString }).Build();
            var repository = new PostgresOutboxRepository(configuration);
            var cutoff = DateTimeOffset.UtcNow.AddDays(-30);
            Assert.Equal(1, await repository.DeletePublishedBeforeAsync(cutoff, 1));
            Assert.Equal(1, await repository.DeletePublishedBeforeAsync(cutoff, 10));
            Assert.Equal(0, await repository.DeletePublishedBeforeAsync(cutoff, 10));
            await using var count = new NpgsqlCommand("SELECT count(*) FROM outbox_messages", connection);
            Assert.Equal(5L, await count.ExecuteScalarAsync());
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
