using Microsoft.Extensions.Configuration;
using Npgsql;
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
        (Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=10";

    private static bool IsPostgresAvailable()
    {
        try { using var conn = new NpgsqlConnection(GetConnectionString()); conn.Open(); return true; }
        catch { return false; }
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
                quarantine_reason text
            );
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS lease_until timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantined_at timestamp with time zone;
            ALTER TABLE outbox_messages ADD COLUMN IF NOT EXISTS quarantine_reason text;
            """,
            conn);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Postgres_ClaimUsesAtomicLease_AndExpiryAllowsReclaim()
    {
        if (!IsPostgresAvailable()) return;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = GetConnectionString(),
                ["Outbox:LeaseSeconds"] = "60"
            })
            .Build();

        await using var connection = new NpgsqlConnection(GetConnectionString());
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

        try
        {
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
        finally
        {
            await using var cleanup = new NpgsqlCommand(
                "DELETE FROM outbox_messages WHERE id = @id1 OR id = @id2;", connection);
            cleanup.Parameters.AddWithValue("id1", id1);
            cleanup.Parameters.AddWithValue("id2", id2);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Postgres_WriteOnSharedTransaction_IsAtomicWithCaller()
    {
        if (!IsPostgresAvailable()) return;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = GetConnectionString()
            })
            .Build();

        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await EnsureOutboxTableAsync(connection);

        var repo = new PostgresOutboxRepository(configuration);
        var id = Guid.NewGuid();

        // Viết 2 message trên cùng connection/transaction; rollback → không còn message nào.
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await repo.WriteAsync("demo", "agg-x", "demo.created", new { n = 1 }, connection, tx);
            await repo.WriteAsync("demo", "agg-x", "demo.created", new { n = 2 }, connection, tx);
            await tx.RollbackAsync();
        }

        try
        {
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
        finally
        {
            await using var cleanup = new NpgsqlCommand(
                "DELETE FROM outbox_messages WHERE aggregate_id = @agg;", connection);
            cleanup.Parameters.AddWithValue("agg", "agg-x");
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}