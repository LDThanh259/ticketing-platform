using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Npgsql;
using Ticketing.Infrastructure.Inbox;

namespace Ticketing.Infrastructure.Outbox;

public sealed record OutboxMessage(
    Guid Id,
    string AggregateType,
    string AggregateId,
    string EventType,
    string PayloadJson,
    DateTimeOffset OccurredAt,
    DateTimeOffset? PublishedAt,
    int Attempts,
    DateTimeOffset NextAttemptAt,
    string? LastError);

public interface IOutboxRepository
{
    Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default);
    Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default);
    Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default);
    Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default);
}

public interface IOutboxPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default);
}

public sealed class InMemoryOutboxRepository : IOutboxRepository
{
    private readonly ConcurrentDictionary<Guid, OutboxMessage> _messages = new();

    public Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        var message = new OutboxMessage(
            id,
            aggregateType,
            aggregateId,
            eventType,
            JsonSerializer.Serialize(payload),
            DateTimeOffset.UtcNow,
            null,
            0,
            DateTimeOffset.UtcNow,
            null);
        _messages[id] = message;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var pending = _messages.Values
            .Where(m => m.PublishedAt is null && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt)
            .Take(limit)
            .Select(m =>
            {
                var claimed = m with { Attempts = m.Attempts + 1 };
                _messages[m.Id] = claimed;
                return claimed;
            })
            .ToList();
        return Task.FromResult<IReadOnlyList<OutboxMessage>>(pending);
    }

    public Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (_messages.TryGetValue(id, out var message))
        {
            _messages[id] = message with { PublishedAt = DateTimeOffset.UtcNow, LastError = null };
        }

        return Task.CompletedTask;
    }

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
    {
        if (_messages.TryGetValue(id, out var message))
        {
            _messages[id] = message with { LastError = error, NextAttemptAt = nextAttemptAt };
        }

        return Task.CompletedTask;
    }

    public Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_messages.Values.LongCount(m => m.PublishedAt is null));
}

public sealed class PostgresOutboxRepository(IConfiguration configuration) : IOutboxRepository
{
    public async Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO outbox_messages (
                id, aggregate_type, aggregate_id, event_type, payload_json,
                occurred_at, published_at, attempts, next_attempt_at, last_error)
            VALUES (
                @id, @aggregate_type, @aggregate_id, @event_type, @payload_json::jsonb,
                now(), NULL, 0, now(), NULL);
            """,
            connection);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("aggregate_type", aggregateType);
        cmd.Parameters.AddWithValue("aggregate_id", aggregateId);
        cmd.Parameters.AddWithValue("event_type", eventType);
        cmd.Parameters.AddWithValue("payload_json", JsonSerializer.Serialize(payload));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            WITH cte AS (
                SELECT id
                FROM outbox_messages
                WHERE published_at IS NULL
                  AND next_attempt_at <= now()
                ORDER BY next_attempt_at
                FOR UPDATE SKIP LOCKED
                LIMIT @limit
            )
            UPDATE outbox_messages m
            SET attempts = m.attempts + 1
            FROM cte
            WHERE m.id = cte.id
            RETURNING m.id, m.aggregate_type, m.aggregate_id, m.event_type, m.payload_json::text,
                      m.occurred_at, m.published_at, m.attempts, m.next_attempt_at, m.last_error;
            """,
            connection,
            tx);
        cmd.Parameters.AddWithValue("limit", limit);

        var results = new List<OutboxMessage>();
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(ReadMessage(reader));
            }
        }

        await tx.CommitAsync(cancellationToken);
        return results;
    }

    public async Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET published_at = now(), last_error = NULL
            WHERE id = @id;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET last_error = @error, next_attempt_at = @next_attempt_at
            WHERE id = @id;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("error", error);
        cmd.Parameters.AddWithValue("next_attempt_at", nextAttemptAt.UtcDateTime);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM outbox_messages WHERE published_at IS NULL;",
            connection);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var cs = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(cs))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresOutboxRepository.");
        }

        var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static OutboxMessage ReadMessage(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)),
            reader.IsDBNull(6) ? null : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc)),
            reader.GetInt32(7),
            new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(8), DateTimeKind.Utc)),
            reader.IsDBNull(9) ? null : reader.GetString(9));
}

public static class OutboxMetrics
{
    public static readonly Meter Meter = new("Ticketing.Infrastructure.Outbox");
    public static readonly ObservableGauge<long> Backlog = Meter.CreateObservableGauge(
        "outbox_backlog",
        () => _backlogObserver?.Invoke() ?? 0,
        description: "Unpublished outbox messages");

    private static Func<long>? _backlogObserver;

    public static void SetBacklogObserver(Func<long> observer) => _backlogObserver = observer;
}

public sealed class FakeOutboxPublisher(ILogger<FakeOutboxPublisher> logger, IInboxRepository inbox) : IOutboxPublisher
{
    public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default)
    {
        // Idempotent fake consumer: inbox unique key prevents duplicate side effects.
        var alreadyProcessed = await inbox.IsProcessedAsync("fake-publisher", message.Id.ToString("n"), cancellationToken);
        if (alreadyProcessed)
        {
            logger.LogInformation("Outbox message {MessageId} already processed; skipping.", message.Id);
            return;
        }

        logger.LogInformation(
            "Publishing fake outbox event {EventType} for {AggregateType}/{AggregateId}",
            message.EventType,
            message.AggregateType,
            message.AggregateId);

        await inbox.MarkProcessedAsync("fake-publisher", message.Id.ToString("n"), message.PayloadJson, cancellationToken);
    }
}
