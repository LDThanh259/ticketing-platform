using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Ticketing.Infrastructure.Inbox;

namespace Ticketing.Infrastructure.Outbox;

internal static class OutboxCorrelationContext
{
    public static string? CurrentId() =>
        Activity.Current?.GetTagItem("correlation.id") as string
        ?? (Activity.Current is { } activity ? activity.TraceId.ToString() : null);
}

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
    DateTimeOffset? LeaseUntil,
    string? LastError)
{
    public DateTimeOffset? QuarantinedAt { get; init; }
    public string? QuarantineReason { get; init; }
    public string? CorrelationId { get; init; }
}

public interface IOutboxRepository
{
    Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ghi outbox message trong cùng connection/transaction của aggregate caller —
    /// đảm bảo message chỉ tồn tại khi thay đổi nghiệp vụ được commit (transaction outbox, ADR-006).
    /// Không sở hữu vòng đời connection/transaction; caller phải commit.
    /// </summary>
    Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default);
    Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default);
    async Task<bool> MarkPublishedAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default)
    {
        await MarkPublishedAsync(id, cancellationToken);
        return true;
    }
    Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default);
    /// <summary>
    /// Conditional form used by a worker so a stale lease cannot release a newer claim.
    /// Implementations that do not need the guard inherit this compatibility overload.
    /// </summary>
    Task MarkFailedAsync(Guid id, int expectedAttempts, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
        => MarkFailedAsync(id, error, nextAttemptAt, cancellationToken);
    /// <summary>
    /// Quarantines a message once. Legacy callers may omit the expected attempt count;
    /// the worker supplies it to reject a stale lease.
    /// </summary>
    Task QuarantineAsync(Guid id, string reason, CancellationToken cancellationToken = default);
    Task QuarantineAsync(Guid id, int expectedAttempts, string reason, CancellationToken cancellationToken = default)
        => QuarantineAsync(id, reason, cancellationToken);
    Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default);
    Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default) => Task.FromResult(0L);
    Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0d);
    Task<IReadOnlyList<OutboxMessage>> ListQuarantinedAsync(int limit, int offset, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OutboxMessage>>([]);
    Task<bool> ReplayQuarantinedAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(false);
    Task<bool> RenewLeaseAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default) => Task.FromResult(true);
}

public interface IOutboxPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// In-memory outbox dùng cho dev/test không có PostgreSQL.
/// Claim mô phỏng lease giống Postgres (message đang lease không được claim lại cho tới khi hết hạn)
/// để test worker đơn tiến trình và 2 worker không double-claim.
/// </summary>
public sealed class InMemoryOutboxRepository : IOutboxRepository
{
    private readonly ConcurrentDictionary<Guid, OutboxMessage> _messages = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _lease;
    private readonly Func<DateTimeOffset> _clock;

    public InMemoryOutboxRepository(TimeSpan? lease = null, Func<DateTimeOffset>? clock = null)
    {
        _lease = lease ?? TimeSpan.FromSeconds(30);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)
    {
        var now = _clock();
        var id = Guid.NewGuid();
        var message = new OutboxMessage(
            id,
            aggregateType,
            aggregateId,
            eventType,
            JsonSerializer.Serialize(payload),
            now,
            null,
            0,
            now,
            null,
            null);
        message = message with { CorrelationId = OutboxCorrelationContext.CurrentId() };
        _messages[id] = message;
        return Task.CompletedTask;
    }

    public Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default)
        => WriteAsync(aggregateType, aggregateId, eventType, payload, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = _clock();
            var claimed = new List<OutboxMessage>();
            foreach (var id in _messages.Keys.OrderBy(id => _messages[id].NextAttemptAt))
            {
                if (claimed.Count >= limit) break;
                var message = _messages[id];
                if (message.PublishedAt is not null || message.QuarantinedAt is not null || message.NextAttemptAt > now) continue;
                if (message.LeaseUntil is not null && message.LeaseUntil > now) continue;

                var leased = message with { Attempts = message.Attempts + 1, LeaseUntil = now + _lease };
                _messages[id] = leased;
                claimed.Add(leased);
            }

            return claimed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_messages.TryGetValue(id, out var message))
            {
                _messages[id] = message with
                {
                    PublishedAt = _clock(),
                    QuarantinedAt = null,
                    QuarantineReason = null,
                    LeaseUntil = null,
                    LastError = null,
                };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> MarkPublishedAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_messages.TryGetValue(id, out var message) || message.Attempts != expectedAttempts
                || message.QuarantinedAt is not null || message.PublishedAt is not null)
                return false;

            _messages[id] = message with
            {
                PublishedAt = _clock(),
                QuarantinedAt = null,
                QuarantineReason = null,
                LeaseUntil = null,
                LastError = null,
            };
            return true;
        }
        finally { _gate.Release(); }
    }

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
        => MarkFailedCoreAsync(id, null, error, nextAttemptAt, cancellationToken);

    public Task MarkFailedAsync(Guid id, int expectedAttempts, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
        => MarkFailedCoreAsync(id, expectedAttempts, error, nextAttemptAt, cancellationToken);

    private async Task MarkFailedCoreAsync(
        Guid id,
        int? expectedAttempts,
        string error,
        DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_messages.TryGetValue(id, out var message)
                && message.PublishedAt is null && message.QuarantinedAt is null
                && (expectedAttempts is null || message.Attempts == expectedAttempts.Value))
            {
                _messages[id] = message with { LastError = error, NextAttemptAt = nextAttemptAt, LeaseUntil = null };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task QuarantineAsync(Guid id, string reason, CancellationToken cancellationToken = default)
        => QuarantineCoreAsync(id, null, reason, cancellationToken);

    public Task QuarantineAsync(Guid id, int expectedAttempts, string reason, CancellationToken cancellationToken = default)
        => QuarantineCoreAsync(id, expectedAttempts, reason, cancellationToken);

    private async Task QuarantineCoreAsync(
        Guid id,
        int? expectedAttempts,
        string reason,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_messages.TryGetValue(id, out var message)
                && message.PublishedAt is null && message.QuarantinedAt is null
                && (expectedAttempts is null || message.Attempts == expectedAttempts.Value))
            {
                _messages[id] = message with
                {
                    QuarantinedAt = _clock(),
                    QuarantineReason = reason,
                    LastError = reason,
                    LeaseUntil = null,
                };
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_messages.Values.LongCount(m => m.PublishedAt is null));

    public Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_messages.Values.LongCount(m => m.PublishedAt is null && m.QuarantinedAt is not null));

    public Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default)
    {
        var oldest = _messages.Values
            .Where(m => m.PublishedAt is null && m.QuarantinedAt is null)
            .Select(m => (DateTimeOffset?)m.OccurredAt)
            .Min();
        return Task.FromResult(oldest is null ? 0 : Math.Max(0, (_clock() - oldest.Value).TotalSeconds));
    }

    public Task<IReadOnlyList<OutboxMessage>> ListQuarantinedAsync(int limit, int offset, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OutboxMessage>>(_messages.Values
            .Where(m => m.PublishedAt is null && m.QuarantinedAt is not null)
            .OrderBy(m => m.QuarantinedAt)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(limit, 1, 100))
            .ToArray());

    public async Task<bool> ReplayQuarantinedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_messages.TryGetValue(id, out var message) || message.PublishedAt is not null || message.QuarantinedAt is null)
                return false;
            _messages[id] = message with
            {
                Attempts = 0,
                NextAttemptAt = _clock(),
                LeaseUntil = null,
                QuarantinedAt = null,
                QuarantineReason = null,
                LastError = null
            };
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> RenewLeaseAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_messages.TryGetValue(id, out var message) || message.Attempts != expectedAttempts
                || message.PublishedAt is not null || message.QuarantinedAt is not null)
                return false;
            _messages[id] = message with { LeaseUntil = _clock() + _lease };
            return true;
        }
        finally { _gate.Release(); }
    }
}

public sealed class PostgresOutboxRepository : IOutboxRepository
{
    private const string InsertSql = """
        INSERT INTO outbox_messages (
            id, aggregate_type, aggregate_id, event_type, payload_json,
            occurred_at, published_at, attempts, next_attempt_at, last_error, correlation_id)
        VALUES (
            @id, @aggregate_type, @aggregate_id, @event_type, @payload_json::jsonb,
            now(), NULL, 0, now(), NULL, @correlation_id);
        """;

    private readonly IConfiguration _configuration;
    private readonly double _leaseSeconds;

    public PostgresOutboxRepository(IConfiguration configuration)
    {
        _configuration = configuration;
        _leaseSeconds = configuration.GetValue<double>("Outbox:LeaseSeconds", 30);
    }

    public async Task WriteAsync(string aggregateType, string aggregateId, string eventType, object payload, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await WriteCoreAsync(aggregateType, aggregateId, eventType, payload, connection, transaction: null, cancellationToken);
    }

    public async Task WriteAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        if (connection is null)
            throw new ArgumentNullException(nameof(connection));

        await WriteCoreAsync(aggregateType, aggregateId, eventType, payload, connection, transaction, cancellationToken);
    }

    private static async Task WriteCoreAsync(
        string aggregateType,
        string aggregateId,
        string eventType,
        object payload,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(InsertSql, connection, transaction);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("aggregate_type", aggregateType);
        cmd.Parameters.AddWithValue("aggregate_id", aggregateId);
        cmd.Parameters.AddWithValue("event_type", eventType);
        cmd.Parameters.AddWithValue("payload_json", JsonSerializer.Serialize(payload));
        cmd.Parameters.Add("correlation_id", NpgsqlDbType.Text).Value =
            (object?)OutboxCorrelationContext.CurrentId() ?? DBNull.Value;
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
                  AND quarantined_at IS NULL
                  AND next_attempt_at <= now()
                  AND (lease_until IS NULL OR lease_until < now())
                ORDER BY next_attempt_at
                FOR UPDATE SKIP LOCKED
                LIMIT @limit
            )
            UPDATE outbox_messages m
            SET attempts = m.attempts + 1,
                lease_until = now() + make_interval(secs => @lease_seconds)
            FROM cte
            WHERE m.id = cte.id
            RETURNING m.id, m.aggregate_type, m.aggregate_id, m.event_type, m.payload_json::text,
                      m.occurred_at, m.published_at, m.attempts, m.next_attempt_at, m.lease_until, m.last_error,
                      m.quarantined_at, m.quarantine_reason, m.correlation_id;
            """,
            connection,
            tx);
        cmd.Parameters.AddWithValue("limit", limit);
        cmd.Parameters.AddWithValue("lease_seconds", _leaseSeconds);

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
            SET published_at = now(), last_error = NULL, lease_until = NULL,
                quarantined_at = NULL, quarantine_reason = NULL
            WHERE id = @id;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> MarkPublishedAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET published_at = now(), last_error = NULL, lease_until = NULL,
                quarantined_at = NULL, quarantine_reason = NULL
            WHERE id = @id AND attempts = @attempts AND published_at IS NULL AND quarantined_at IS NULL;
            """, connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("attempts", expectedAttempts);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public Task MarkFailedAsync(Guid id, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
        => MarkFailedCoreAsync(id, null, error, nextAttemptAt, cancellationToken);

    public Task MarkFailedAsync(Guid id, int expectedAttempts, string error, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken = default)
        => MarkFailedCoreAsync(id, expectedAttempts, error, nextAttemptAt, cancellationToken);

    private async Task MarkFailedCoreAsync(
        Guid id,
        int? expectedAttempts,
        string error,
        DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET last_error = @error, next_attempt_at = @next_attempt_at, lease_until = NULL
            WHERE id = @id AND published_at IS NULL AND quarantined_at IS NULL
                AND (@expected_attempts IS NULL OR attempts = @expected_attempts);
            """,
            connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.Add("expected_attempts", NpgsqlDbType.Integer).Value = expectedAttempts is int value
            ? value
            : DBNull.Value;
        cmd.Parameters.AddWithValue("error", error);
        cmd.Parameters.AddWithValue("next_attempt_at", nextAttemptAt.UtcDateTime);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task QuarantineAsync(Guid id, string reason, CancellationToken cancellationToken = default)
        => QuarantineCoreAsync(id, null, reason, cancellationToken);

    public Task QuarantineAsync(Guid id, int expectedAttempts, string reason, CancellationToken cancellationToken = default)
        => QuarantineCoreAsync(id, expectedAttempts, reason, cancellationToken);

    private async Task QuarantineCoreAsync(
        Guid id,
        int? expectedAttempts,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET quarantined_at = now(), quarantine_reason = @reason,
                last_error = @reason, lease_until = NULL
            WHERE id = @id AND published_at IS NULL AND quarantined_at IS NULL
                AND (@expected_attempts IS NULL OR attempts = @expected_attempts);
            """,
            connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.Add("expected_attempts", NpgsqlDbType.Integer).Value = expectedAttempts is int value
            ? value
            : DBNull.Value;
        cmd.Parameters.AddWithValue("reason", reason);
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

    public async Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM outbox_messages WHERE published_at IS NULL AND quarantined_at IS NOT NULL;", connection);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COALESCE(EXTRACT(EPOCH FROM now() - MIN(occurred_at)), 0) FROM outbox_messages WHERE published_at IS NULL AND quarantined_at IS NULL;",
            connection);
        return Convert.ToDouble(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<OutboxMessage>> ListQuarantinedAsync(int limit, int offset, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, aggregate_type, aggregate_id, event_type, payload_json::text,
                   occurred_at, published_at, attempts, next_attempt_at, lease_until, last_error,
                   quarantined_at, quarantine_reason, correlation_id
            FROM outbox_messages
            WHERE published_at IS NULL AND quarantined_at IS NOT NULL
            ORDER BY quarantined_at, id
            LIMIT @limit OFFSET @offset;
            """, connection);
        cmd.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, 100));
        cmd.Parameters.AddWithValue("offset", Math.Max(offset, 0));
        var result = new List<OutboxMessage>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadMessage(reader));
        return result;
    }

    public async Task<bool> ReplayQuarantinedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET attempts = 0, next_attempt_at = now(), lease_until = NULL,
                quarantined_at = NULL, quarantine_reason = NULL, last_error = NULL
            WHERE id = @id AND published_at IS NULL AND quarantined_at IS NOT NULL;
            """, connection);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> RenewLeaseAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET lease_until = now() + make_interval(secs => @lease_seconds)
            WHERE id = @id AND attempts = @attempts AND published_at IS NULL AND quarantined_at IS NULL;
            """, connection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("attempts", expectedAttempts);
        cmd.Parameters.AddWithValue("lease_seconds", _leaseSeconds);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var cs = _configuration.GetConnectionString("Postgres");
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
            reader.IsDBNull(9) ? null : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(9), DateTimeKind.Utc)),
            reader.IsDBNull(10) ? null : reader.GetString(10))
        {
            QuarantinedAt = reader.IsDBNull(11) ? null : new DateTimeOffset(
                DateTime.SpecifyKind(reader.GetDateTime(11), DateTimeKind.Utc)),
            QuarantineReason = reader.IsDBNull(12) ? null : reader.GetString(12),
            CorrelationId = reader.IsDBNull(13) ? null : reader.GetString(13),
        };

}

public static class OutboxMetrics
{
    public static readonly Meter Meter = new("Ticketing.Infrastructure.Outbox");
    public static readonly ObservableGauge<long> Backlog = Meter.CreateObservableGauge(
        "outbox_backlog",
        () => _backlogObserver?.Invoke() ?? 0,
        description: "Unpublished outbox messages, including quarantined messages");
    public static readonly ObservableGauge<long> Quarantined = Meter.CreateObservableGauge(
        "outbox_quarantined_count",
        () => _quarantinedObserver?.Invoke() ?? 0,
        description: "Unpublished outbox messages in quarantine");
    public static readonly ObservableGauge<double> OldestPendingAge = Meter.CreateObservableGauge(
        "outbox_oldest_pending_age",
        () => _oldestPendingAgeObserver?.Invoke() ?? 0,
        unit: "s",
        description: "Age in seconds of the oldest retryable outbox message");

    private static Func<long>? _backlogObserver;
    private static Func<long>? _quarantinedObserver;
    private static Func<double>? _oldestPendingAgeObserver;

    public static void SetBacklogObserver(Func<long> observer) => _backlogObserver = observer;
    public static void SetQuarantinedObserver(Func<long> observer) => _quarantinedObserver = observer;
    public static void SetOldestPendingAgeObserver(Func<double> observer) => _oldestPendingAgeObserver = observer;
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
