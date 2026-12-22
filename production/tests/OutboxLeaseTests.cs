using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Api;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// NEN_TANG-006 — Claim lease: message đang lease không được claim bởi worker khác;
/// hết hạn lease cho phép claim lại; published/failed giải phóng lease.
/// In-memory tests deterministic (bơm clock); integration Postgres chạy khi có DB.
/// </summary>
public sealed class OutboxLeaseTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 6, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Claim_SetsLease_SecondWorkerCannotDoubleClaim()
    {
        var now = Start;
        var outbox = new InMemoryOutboxRepository(lease: TimeSpan.FromMinutes(2), clock: () => now);
        await outbox.WriteAsync("demo", "agg-1", "demo.created", new { ok = true });

        var first = await outbox.ClaimPendingAsync(10);
        var message = Assert.Single(first);
        Assert.Equal(1, message.Attempts);
        Assert.NotNull(message.LeaseUntil);
        Assert.True(message.LeaseUntil > now);

        // Worker thứ hai claim ngay lập tức → không lấy được message đang lease.
        Assert.Empty(await outbox.ClaimPendingAsync(10));
    }

    [Fact]
    public async Task Claim_LeaseExpiry_AllowsReclaim_AndIncrementsAttempts()
    {
        var now = Start;
        var outbox = new InMemoryOutboxRepository(lease: TimeSpan.FromMinutes(2), clock: () => now);
        await outbox.WriteAsync("demo", "agg-1", "demo.created", new { ok = true });

        var first = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.Equal(1, first.Attempts);

        // Mô phỏng worker crash: lease không được giải phóng, chỉ hết hạn theo thời gian.
        now = Start.AddMinutes(3);

        var reclaimed = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.Equal(first.Id, reclaimed.Id);
        Assert.Equal(2, reclaimed.Attempts);
        Assert.Equal(1, await outbox.GetBacklogCountAsync());
    }

    [Fact]
    public async Task Claim_WithRegisteredEventTypes_DoesNotLeaseUnsupportedMessages()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "supported", "demo.supported", new { });
        await outbox.WriteAsync("business", "unsupported", "payment.unsupported", new { });
        await outbox.WriteAsync("demo", "smoke", "demo.smoke.event", new { });

        var claimed = await outbox.ClaimPendingAsync(
            10, OutboxLane.All, ["demo.supported", "demo.*"]);

        Assert.Equal(
            new[] { "demo.smoke.event", "demo.supported" },
            claimed.Select(message => message.EventType).OrderBy(value => value, StringComparer.Ordinal));
        var unsupported = Assert.Single(await outbox.ClaimPendingAsync(
            10, OutboxLane.All, ["payment.unsupported"]));
        Assert.Equal("payment.unsupported", unsupported.EventType);
        Assert.Equal(1, unsupported.Attempts);
    }

    [Fact]
    public async Task TwoWorkersConcurrently_ClaimDistinctMessages()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-1", "demo.created", new { n = 1 });
        await outbox.WriteAsync("demo", "agg-2", "demo.created", new { n = 2 });

        var worker1 = outbox.ClaimPendingAsync(1);
        var worker2 = outbox.ClaimPendingAsync(1);
        var results = await Task.WhenAll(worker1, worker2);

        var ids = results.SelectMany(r => r).Select(m => m.Id).Distinct().ToList();
        Assert.Equal(2, ids.Count);
        Assert.All(results.SelectMany(r => r), m => Assert.Equal(1, m.Attempts));
    }

    [Fact]
    public async Task MarkPublished_ClearsLease_AndRemovesFromBacklog()
    {
        var outbox = new InMemoryOutboxRepository();
        await outbox.WriteAsync("demo", "agg-1", "demo.created", new { ok = true });

        var claimed = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.NotNull(claimed.LeaseUntil);

        await outbox.MarkPublishedAsync(claimed.Id);
        Assert.Equal(0, await outbox.GetBacklogCountAsync());
        Assert.Empty(await outbox.ClaimPendingAsync(10));
    }

    [Fact]
    public async Task MarkFailed_ClearsLease_AndRetryOnlyAfterNextAttemptAt()
    {
        var now = Start;
        var outbox = new InMemoryOutboxRepository(lease: TimeSpan.FromMinutes(2), clock: () => now);
        await outbox.WriteAsync("demo", "agg-2", "demo.failed", new { ok = false });

        var claimed = Assert.Single(await outbox.ClaimPendingAsync(1));
        Assert.NotNull(claimed.LeaseUntil);

        // Lease được giải phóng khi đánh dấu failed; retry do next_attempt_at điều khiển.
        var next = now.AddSeconds(30);
        await outbox.MarkFailedAsync(claimed.Id, claimed.Attempts, "boom", next);

        Assert.Empty(await outbox.ClaimPendingAsync(10)); // chưa tới giờ retry

        now = next.AddSeconds(1);
        var retried = Assert.Single(await outbox.ClaimPendingAsync(10));
        Assert.Equal(claimed.Id, retried.Id);
        Assert.Equal(2, retried.Attempts);
    }

    // ---- Integration Postgres (chạy khi có DB thật; bỏ qua nếu không có) ----

    private static string GetConnectionString() =>
        PaymentPostgresFixture.Resolve() + ";Maximum Pool Size=30";

    private static async Task<IsolatedOutboxSchema> CreateIsolatedSchemaAsync()
    {
        var adminConnectionString = GetConnectionString();
        var schemaName = $"outbox_test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE SCHEMA \"{schemaName}\";", connection);
        await create.ExecuteNonQueryAsync();
        var builder = new NpgsqlConnectionStringBuilder(adminConnectionString) { SearchPath = schemaName };
        return new IsolatedOutboxSchema(adminConnectionString, schemaName, builder.ConnectionString);
    }

    private sealed class IsolatedOutboxSchema(
        string adminConnectionString,
        string schemaName,
        string connectionString) : IAsyncDisposable
    {
        public string ConnectionString { get; } = connectionString;

        public async ValueTask DisposeAsync()
        {
            await using var connection = new NpgsqlConnection(adminConnectionString);
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schemaName}\" CASCADE;", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task EnsureOutboxTableAsync(NpgsqlConnection conn)
    {
        await using var cmd = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS outbox_messages (
                id uuid PRIMARY KEY,
                aggregate_type text NOT NULL,
                aggregate_id text NOT NULL,
                event_type text NOT NULL,
                payload_json jsonb NOT NULL,
                occurred_at timestamp with time zone NOT NULL DEFAULT now(),
                published_at timestamp with time zone,
                attempts integer NOT NULL DEFAULT 0,
                next_attempt_at timestamp with time zone NOT NULL DEFAULT now(),
                lease_until timestamp with time zone,
                last_error text,
                quarantined_at timestamp with time zone,
                quarantine_reason text,
                correlation_id text
            );
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS lease_until timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantined_at timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantine_reason text;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS correlation_id text;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS dismissed_at timestamp with time zone;

            CREATE TABLE IF NOT EXISTS inbox_messages (
                consumer text NOT NULL,
                message_id text NOT NULL,
                processed_at timestamp with time zone DEFAULT now(),
                result_hash text,
                lease_until timestamp with time zone,
                claim_token uuid,
                CONSTRAINT inbox_messages_pk PRIMARY KEY (consumer, message_id)
            );
            ALTER TABLE inbox_messages ALTER COLUMN processed_at DROP NOT NULL;
            """,
            conn);
        await cmd.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task Postgres_ClaimUsesAtomicLease_AndExpiryAllowsReclaim()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Outbox:LeaseSeconds"] = "60"
            })
            .Build();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await EnsureOutboxTableAsync(connection);

        var repo = new PostgresOutboxRepository(configuration);
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();

        await using (var cmd = new NpgsqlCommand(
            """
            INSERT INTO outbox_messages (id, aggregate_type, aggregate_id, event_type, payload_json)
            VALUES (@id1, 'demo', 'a', 'demo.created', '{"n":1}'::jsonb),
                   (@id2, 'demo', 'b', 'demo.created', '{"n":2}'::jsonb);
            """, connection))
        {
            cmd.Parameters.AddWithValue("id1", id1);
            cmd.Parameters.AddWithValue("id2", id2);
            await cmd.ExecuteNonQueryAsync();
        }

        var first = await repo.ClaimPendingAsync(10);
        Assert.Equal(2, first.Count);
        Assert.All(first, m => Assert.NotNull(m.LeaseUntil));

        // Worker khác (hoặc replica khác) claim ngay → không lấy message đang lease.
        Assert.Empty(await repo.ClaimPendingAsync(10));

        // Ép hết hạn lease → claim lại được, attempts tăng.
        await using (var expire = new NpgsqlCommand(
            "UPDATE outbox_messages SET lease_until = now() - interval '1 second' WHERE id = @id1 OR id = @id2;",
            connection))
        {
            expire.Parameters.AddWithValue("id1", id1);
            expire.Parameters.AddWithValue("id2", id2);
            await expire.ExecuteNonQueryAsync();
        }

        var second = await repo.ClaimPendingAsync(10);
        Assert.Equal(2, second.Count);
        Assert.All(second, m => Assert.Equal(2, m.Attempts));

        await repo.MarkPublishedAsync(id1);
        Assert.Equal(1, await repo.GetBacklogCountAsync());

        // id2 đang giữ lease mới từ lần claim thứ 2 → ép hết hạn rồi mới claim lại được.
        await using (var expire = new NpgsqlCommand(
            "UPDATE outbox_messages SET lease_until = now() - interval '1 second' WHERE id = @id2;",
            connection))
        {
            expire.Parameters.AddWithValue("id2", id2);
            await expire.ExecuteNonQueryAsync();
        }

        var remaining = Assert.Single(await repo.ClaimPendingAsync(10));
        Assert.Equal(id2, remaining.Id);
        Assert.Equal(3, remaining.Attempts);
    }

    [PostgresFact]
    public async Task Postgres_ClaimOnlyLeasesRegisteredEventTypes()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Outbox:LeaseSeconds"] = "60"
            })
            .Build();

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await EnsureOutboxTableAsync(connection);
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO outbox_messages (id, aggregate_type, aggregate_id, event_type, payload_json)
                VALUES (@supported, 'demo', 'supported', 'demo.supported', '{}'::jsonb),
                       (@unsupported, 'business', 'unsupported', 'payment.unsupported', '{}'::jsonb),
                       (@smoke, 'demo', 'smoke', 'demo.smoke.event', '{}'::jsonb);
                """, connection);
            insert.Parameters.AddWithValue("supported", Guid.NewGuid());
            insert.Parameters.AddWithValue("unsupported", Guid.NewGuid());
            insert.Parameters.AddWithValue("smoke", Guid.NewGuid());
            await insert.ExecuteNonQueryAsync();
        }

        var repository = new PostgresOutboxRepository(configuration);
        var supported = await repository.ClaimPendingAsync(
            10, OutboxLane.All, ["demo.supported", "demo.*"]);
        Assert.Equal(
            new[] { "demo.smoke.event", "demo.supported" },
            supported.Select(message => message.EventType).OrderBy(value => value, StringComparer.Ordinal));
        var unsupported = Assert.Single(await repository.ClaimPendingAsync(
            10, OutboxLane.All, ["payment.unsupported"]));
        Assert.Equal("payment.unsupported", unsupported.EventType);
        Assert.Equal(1, unsupported.Attempts);
    }

    [PostgresFact]
    public async Task Postgres_PayPalWebhookBelongsToMoneyLaneAndQuarantineGroup()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = schema.ConnectionString
        }).Build();
        await using (var connection = new NpgsqlConnection(schema.ConnectionString))
        {
            await connection.OpenAsync();
            await EnsureOutboxTableAsync(connection);
        }
        var repository = new PostgresOutboxRepository(configuration);
        const string webhookType = "payment.paypal_webhook_received";
        await repository.WriteAsync("media", "image", "media.ready", new { });
        await repository.WriteAsync("payment", "webhook", webhookType, new { });
        var auxiliary = Assert.Single(await repository.ClaimPendingAsync(10, OutboxLane.Auxiliary));
        Assert.Equal("media.ready", auxiliary.EventType);
        var money = Assert.Single(await repository.ClaimPendingAsync(10, OutboxLane.Money, [webhookType]));
        Assert.Equal(webhookType, money.EventType);
        await repository.QuarantineAsync(money.Id, money.Attempts, "test");
        Assert.Equal(1, (await repository.GetQuarantinedCountsByGroupAsync())["money"]);
    }

    [PostgresFact]
    public async Task Postgres_TwoWorkersProcessHundredMessagesOnce_ThroughRoutingPublisherAndInbox()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Outbox:Enabled"] = "true",
                ["Outbox:BatchSize"] = "100",
                ["Outbox:LeaseSeconds"] = "3",
                ["Outbox:MaxAttempts"] = "3"
            })
            .Build();
        var ids = Enumerable.Range(0, 100).Select(_ => Guid.NewGuid()).ToArray();

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await EnsureOutboxTableAsync(connection);
            await using var tx = await connection.BeginTransactionAsync();
            await using var seed = new NpgsqlCommand(
                """
                INSERT INTO outbox_messages
                    (id, aggregate_type, aggregate_id, event_type, payload_json, occurred_at)
                VALUES (@id, 'test', @aggregate, @event_type, '{}'::jsonb, @occurred_at);
                """, connection, tx);
            var idParameter = seed.Parameters.Add("id", NpgsqlTypes.NpgsqlDbType.Uuid);
            var aggregateParameter = seed.Parameters.Add("aggregate", NpgsqlTypes.NpgsqlDbType.Text);
            var eventTypeParameter = seed.Parameters.Add("event_type", NpgsqlTypes.NpgsqlDbType.Text);
            var occurredAtParameter = seed.Parameters.Add("occurred_at", NpgsqlTypes.NpgsqlDbType.TimestampTz);
            for (var i = 0; i < ids.Length; i++)
            {
                idParameter.Value = ids[i];
                aggregateParameter.Value = ids[i].ToString("N");
                eventTypeParameter.Value = i == 0 ? "test.slow" : "test.fast";
                occurredAtParameter.Value = i == 0
                    ? DateTimeOffset.UtcNow.AddMinutes(-1)
                    : DateTimeOffset.UtcNow;
                await seed.ExecuteNonQueryAsync();
            }
            await tx.CommitAsync();
        }

        var repository = new PostgresOutboxRepository(configuration);
        var calls = new System.Collections.Concurrent.ConcurrentDictionary<Guid, int>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IOutboxMessageConsumer>(_ =>
            new RecordingOutboxConsumer("test.slow", "test:slow", calls, TimeSpan.FromSeconds(5)));
        services.AddScoped<IOutboxMessageConsumer>(_ =>
            new RecordingOutboxConsumer("test.fast", "test:fast", calls, TimeSpan.Zero));
        await using var serviceProvider = services.BuildServiceProvider();
        var inbox = new PostgresInboxRepository(configuration);
        var publisher = new RoutingOutboxPublisher(
            serviceProvider.GetRequiredService<IServiceScopeFactory>(),
            inbox,
            NullLogger<RoutingOutboxPublisher>.Instance);
        var first = new OutboxWorker(configuration, repository, publisher, NullLogger<OutboxWorker>.Instance);
        var second = new OutboxWorker(configuration, repository, publisher, NullLogger<OutboxWorker>.Instance);
        await Task.WhenAll(
            first.RunOnceAsync(CancellationToken.None),
            second.RunOnceAsync(CancellationToken.None));

        Assert.Equal(ids.Length, calls.Count);
        Assert.All(ids, id => Assert.Equal(1, calls[id]));
        await using var resultConnection = new NpgsqlConnection(connectionString);
        await resultConnection.OpenAsync();
        await using var check = new NpgsqlCommand(
            """
            SELECT COUNT(*) FROM outbox_messages
            WHERE id = ANY(@ids) AND published_at IS NOT NULL;
            """,
            resultConnection);
        check.Parameters.AddWithValue("ids", ids);
        Assert.Equal((long)ids.Length, Convert.ToInt64(await check.ExecuteScalarAsync()));

        await using var inboxCheck = new NpgsqlCommand(
            "SELECT COUNT(*) FROM inbox_messages WHERE message_id = ANY(@message_ids) AND processed_at IS NOT NULL;",
            resultConnection);
        inboxCheck.Parameters.AddWithValue("message_ids", ids.Select(id => id.ToString("n")).ToArray());
        Assert.Equal((long)ids.Length, Convert.ToInt64(await inboxCheck.ExecuteScalarAsync()));
    }

    [PostgresFact]
    public async Task Postgres_WriteOnSharedTransaction_IsAtomicWithCaller()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString
            })
            .Build();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await EnsureOutboxTableAsync(connection);

        var repo = new PostgresOutboxRepository(configuration);

        // Viết 2 message trên cùng connection/transaction; rollback → không còn message nào.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await repo.WriteAsync("demo", "agg-x", "demo.created", new { n = 1 }, connection, tx);
            await repo.WriteAsync("demo", "agg-x", "demo.created", new { n = 2 }, connection, tx);
            await tx.RollbackAsync();
        }

        await using (var cmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM outbox_messages WHERE aggregate_id = @agg;", connection))
        {
            cmd.Parameters.AddWithValue("agg", "agg-x");
            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            Assert.Equal(0, count); // rollback xoá cả outbox INSERT
        }

        // Commit → message tồn tại, có thể claim.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await repo.WriteAsync("demo", "agg-x", "demo.created", new { n = 3 }, connection, tx);
            await tx.CommitAsync();
        }

        Assert.Equal(1, await repo.GetBacklogCountAsync());
        var claimed = Assert.Single(await repo.ClaimPendingAsync(10));
        Assert.NotNull(claimed);
        await repo.MarkPublishedAsync(claimed.Id);
    }

    [PostgresFact]
    public async Task Postgres_StaleWorkerCannotAcknowledgeAfterLeaseReclaimed()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Outbox:LeaseSeconds"] = "30"
            })
            .Build();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await EnsureOutboxTableAsync(connection);

        var repository = new PostgresOutboxRepository(configuration);
        var id = Guid.NewGuid();
        await using (var seed = new NpgsqlCommand(
            "INSERT INTO outbox_messages (id, aggregate_type, aggregate_id, event_type, payload_json) VALUES (@id, 'test', @aggregate, 'test.stale', '{}'::jsonb);",
            connection))
        {
            seed.Parameters.AddWithValue("id", id);
            seed.Parameters.AddWithValue("aggregate", id.ToString("n"));
            await seed.ExecuteNonQueryAsync();
        }
        var firstClaim = Assert.Single(await repository.ClaimPendingAsync(1));
        Assert.Equal(id, firstClaim.Id);
        await using (var expire = new NpgsqlCommand(
            "UPDATE outbox_messages SET lease_until = now() - interval '1 second' WHERE id = @id;",
            connection))
        {
            expire.Parameters.AddWithValue("id", id);
            Assert.Equal(1, await expire.ExecuteNonQueryAsync());
        }

        await using (var leaseCheck = new NpgsqlCommand(
            "SELECT lease_until < now() FROM outbox_messages WHERE id = @id;", connection))
        {
            leaseCheck.Parameters.AddWithValue("id", id);
            Assert.True(Convert.ToBoolean(await leaseCheck.ExecuteScalarAsync()));
        }

        var secondClaim = Assert.Single(await repository.ClaimPendingAsync(1));
        Assert.Equal(firstClaim.Attempts + 1, secondClaim.Attempts);
        Assert.False(await repository.MarkPublishedAsync(id, firstClaim.Attempts));
        Assert.True(await repository.MarkPublishedAsync(id, secondClaim.Attempts));
    }

    [PostgresFact]
    public async Task Postgres_ShutdownDuringMessageLeavesOnlyCurrentLeaseForReclaim()
    {
        await using var schema = await CreateIsolatedSchemaAsync();
        var connectionString = schema.ConnectionString;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Outbox:Enabled"] = "true",
                ["Outbox:BatchSize"] = "2",
                ["Outbox:LeaseSeconds"] = "30",
                ["Outbox:MessageTimeoutSeconds"] = "60"
            })
            .Build();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await EnsureOutboxTableAsync(connection);
        var currentId = Guid.NewGuid();
        var nextId = Guid.NewGuid();
        await using (var seed = new NpgsqlCommand(
            """
            INSERT INTO outbox_messages
                (id, aggregate_type, aggregate_id, event_type, payload_json, occurred_at, next_attempt_at)
            VALUES
                (@current, 'test', 'current', 'test.blocked', '{}'::jsonb, now() - interval '1 minute', now() - interval '1 minute'),
                (@next, 'test', 'next', 'test.untouched', '{}'::jsonb, now(), now());
            """, connection))
        {
            seed.Parameters.AddWithValue("current", currentId);
            seed.Parameters.AddWithValue("next", nextId);
            await seed.ExecuteNonQueryAsync();
        }

        var repository = new PostgresOutboxRepository(configuration);
        var publisher = new BlockingOutboxPublisher();
        var worker = new OutboxWorker(configuration, repository, publisher, NullLogger<OutboxWorker>.Instance);
        using var stopping = new CancellationTokenSource();
        var run = worker.RunOnceAsync(stopping.Token);
        await publisher.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        await using (var check = new NpgsqlCommand(
            "SELECT id, attempts FROM outbox_messages WHERE id = ANY(@ids);", connection))
        {
            check.Parameters.AddWithValue("ids", new[] { currentId, nextId });
            await using var reader = await check.ExecuteReaderAsync();
            var attempts = new Dictionary<Guid, int>();
            while (await reader.ReadAsync()) attempts[reader.GetGuid(0)] = reader.GetInt32(1);
            Assert.Equal(1, attempts[currentId]);
            Assert.Equal(0, attempts[nextId]);
        }

        await using (var expire = new NpgsqlCommand(
            "UPDATE outbox_messages SET lease_until = now() - interval '1 second' WHERE id = @id;", connection))
        {
            expire.Parameters.AddWithValue("id", currentId);
            Assert.Equal(1, await expire.ExecuteNonQueryAsync());
        }

        var reclaimed = Assert.Single(await repository.ClaimPendingAsync(1));
        Assert.Equal(currentId, reclaimed.Id);
        Assert.Equal(2, reclaimed.Attempts);
    }

    private sealed class RecordingOutboxConsumer(
        string eventType,
        string consumerName,
        System.Collections.Concurrent.ConcurrentDictionary<Guid, int> calls,
        TimeSpan delay) : IOutboxMessageConsumer
    {
        public string EventType => eventType;
        public string ConsumerName => consumerName;

        public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
        {
            calls.AddOrUpdate(message.Id, 1, (_, count) => count + 1);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        }
    }

    private sealed class BlockingOutboxPublisher : IOutboxPublisher
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
