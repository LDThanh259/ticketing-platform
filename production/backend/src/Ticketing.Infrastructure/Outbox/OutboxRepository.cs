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
    public DateTimeOffset? DismissedAt { get; init; }
}

public sealed record OutboxAdminAction(
    Guid Id, Guid MessageId, string Action, string Actor, string Reason, DateTimeOffset At);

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
    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit, OutboxLane lane, CancellationToken cancellationToken = default) =>
        ClaimPendingAsync(limit, cancellationToken);
    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit,
        OutboxLane lane,
        IReadOnlyCollection<string> supportedEventTypes,
        CancellationToken cancellationToken = default) =>
        ClaimPendingAsync(limit, lane, cancellationToken);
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
    Task<int> DeletePublishedBeforeAsync(DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken = default)
        => Task.FromResult(0);
    Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default) => Task.FromResult(0L);
    async Task<IReadOnlyDictionary<string, long>> GetQuarantinedCountsByGroupAsync(CancellationToken cancellationToken = default) =>
        new Dictionary<string, long> { ["other"] = await GetQuarantinedCountAsync(cancellationToken) };
    Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default) => Task.FromResult(0d);
    Task<IReadOnlyList<OutboxMessage>> ListQuarantinedAsync(int limit, int offset, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OutboxMessage>>([]);
    Task<bool> ReplayQuarantinedAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(false);
    Task<bool> ReplayQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default) =>
        ReplayQuarantinedAsync(id, cancellationToken);
    Task<bool> DismissQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
    Task<IReadOnlyList<OutboxAdminAction>> ListAdminActionsAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OutboxAdminAction>>([]);
    Task<bool> RenewLeaseAsync(Guid id, int expectedAttempts, CancellationToken cancellationToken = default) => Task.FromResult(true);
}

/// <summary>
/// Separates payment state transitions from notifications and ancillary side effects.
/// Ticket issuance itself is handled by payment.confirmed; ticket.issued only drives
/// delivery notifications and therefore stays in the auxiliary lane.
/// </summary>
public enum OutboxLane
{
    All,
    Money,
    Auxiliary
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
    private readonly List<OutboxAdminAction> _adminActions = [];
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
        OutboxMetrics.Written.Add(1);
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
        => await ClaimPendingAsync(limit, OutboxLane.All, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit, OutboxLane lane, CancellationToken cancellationToken = default)
        => await ClaimPendingCoreAsync(limit, lane, null, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit,
        OutboxLane lane,
        IReadOnlyCollection<string> supportedEventTypes,
        CancellationToken cancellationToken = default)
        => await ClaimPendingCoreAsync(limit, lane, supportedEventTypes, cancellationToken);

    private async Task<IReadOnlyList<OutboxMessage>> ClaimPendingCoreAsync(
        int limit,
        OutboxLane lane,
        IReadOnlyCollection<string>? supportedEventTypes,
        CancellationToken cancellationToken)
    {
        if (supportedEventTypes is { Count: 0 }) return [];
        var supported = supportedEventTypes?.ToHashSet(StringComparer.Ordinal);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = _clock();
            var claimed = new List<OutboxMessage>();
            foreach (var id in _messages.Keys.OrderBy(id => _messages[id].NextAttemptAt))
            {
                if (claimed.Count >= limit) break;
                var message = _messages[id];
                if (!MatchesLane(message.EventType, lane)) continue;
                if (supported is not null
                    && !supported.Contains(message.EventType)
                    && !(supported.Contains("demo.*") && message.EventType.StartsWith("demo.", StringComparison.Ordinal))) continue;
                if (message.PublishedAt is not null || message.QuarantinedAt is not null || message.DismissedAt is not null || message.NextAttemptAt > now) continue;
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

    public async Task<int> DeletePublishedBeforeAsync(DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var ids = _messages.Values.Where(m => m.PublishedAt < cutoff && m.QuarantinedAt is null
                    && m.LeaseUntil is null && m.DismissedAt is null)
                .OrderBy(m => m.PublishedAt).Take(Math.Clamp(batchSize, 1, 1000)).Select(m => m.Id).ToArray();
            foreach (var id in ids) _messages.TryRemove(id, out _);
            return ids.Length;
        }
        finally { _gate.Release(); }
    }

    private static bool MatchesLane(string eventType, OutboxLane lane) => lane switch
    {
        OutboxLane.All => true,
        OutboxLane.Money => OutboxLaneRouting.IsMoneyEvent(eventType),
        OutboxLane.Auxiliary => !OutboxLaneRouting.IsMoneyEvent(eventType),
        _ => false
    };

    public async Task MarkPublishedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_messages.TryGetValue(id, out var message) && message.DismissedAt is null)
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
                && message.PublishedAt is null && message.QuarantinedAt is null && message.DismissedAt is null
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
                && message.PublishedAt is null && message.QuarantinedAt is null && message.DismissedAt is null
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
        Task.FromResult(_messages.Values.LongCount(m => m.PublishedAt is null && m.DismissedAt is null));

    public Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_messages.Values.LongCount(m => m.PublishedAt is null && m.QuarantinedAt is not null && m.DismissedAt is null));

    public Task<IReadOnlyDictionary<string, long>> GetQuarantinedCountsByGroupAsync(CancellationToken cancellationToken = default)
    {
        var counts = new Dictionary<string, long> { ["money"] = 0, ["notification"] = 0, ["other"] = 0 };
        foreach (var message in _messages.Values.Where(m => m.PublishedAt is null && m.QuarantinedAt is not null && m.DismissedAt is null))
            counts[QuarantineGroup(message.EventType)]++;
        return Task.FromResult<IReadOnlyDictionary<string, long>>(counts);
    }

    private static string QuarantineGroup(string eventType) => OutboxLaneRouting.IsMoneyEvent(eventType)
        ? "money"
        : eventType.StartsWith("identity.", StringComparison.Ordinal)
            || eventType is "ticket.issued" or "payment.late_success_refund_pending"
            ? "notification"
            : "other";

    public Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default)
    {
        var oldest = _messages.Values
            .Where(m => m.PublishedAt is null && m.QuarantinedAt is null && m.DismissedAt is null)
            .Select(m => (DateTimeOffset?)m.OccurredAt)
            .Min();
        return Task.FromResult(oldest is null ? 0 : Math.Max(0, (_clock() - oldest.Value).TotalSeconds));
    }

    public Task<IReadOnlyList<OutboxMessage>> ListQuarantinedAsync(int limit, int offset, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OutboxMessage>>(_messages.Values
            .Where(m => m.PublishedAt is null && m.QuarantinedAt is not null && m.DismissedAt is null)
            .OrderBy(m => m.QuarantinedAt)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(limit, 1, 100))
            .ToArray());

    public async Task<bool> ReplayQuarantinedAsync(Guid id, CancellationToken cancellationToken = default)
        => await ReplayQuarantinedAsync(id, "legacy", "Legacy replay call", cancellationToken);

    public async Task<bool> ReplayQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_messages.TryGetValue(id, out var message) || message.PublishedAt is not null || message.QuarantinedAt is null || message.DismissedAt is not null)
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
            _adminActions.Add(new OutboxAdminAction(Guid.NewGuid(), id, "replay", actor, reason, _clock()));
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DismissQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_messages.TryGetValue(id, out var message) || message.PublishedAt is not null
                || message.QuarantinedAt is null || message.DismissedAt is not null)
                return false;
            _messages[id] = message with { DismissedAt = _clock(), LeaseUntil = null };
            _adminActions.Add(new OutboxAdminAction(Guid.NewGuid(), id, "dismiss", actor, reason, _clock()));
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<OutboxAdminAction>> ListAdminActionsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return _adminActions.Where(action => action.MessageId == id).OrderBy(action => action.At).ToArray(); }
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
        OutboxMetrics.Written.Add(1);
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int limit, CancellationToken cancellationToken = default)
        => await ClaimPendingAsync(limit, OutboxLane.All, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit, OutboxLane lane, CancellationToken cancellationToken = default)
        => await ClaimPendingCoreAsync(limit, lane, null, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(
        int limit,
        OutboxLane lane,
        IReadOnlyCollection<string> supportedEventTypes,
        CancellationToken cancellationToken = default)
        => await ClaimPendingCoreAsync(limit, lane, supportedEventTypes, cancellationToken);

    private async Task<IReadOnlyList<OutboxMessage>> ClaimPendingCoreAsync(
        int limit,
        OutboxLane lane,
        IReadOnlyCollection<string>? supportedEventTypes,
        CancellationToken cancellationToken)
    {
        if (supportedEventTypes is { Count: 0 }) return [];
        await using var connection = await OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            WITH cte AS (
                SELECT id
                FROM outbox_messages
                WHERE published_at IS NULL
                  AND quarantined_at IS NULL
                  AND dismissed_at IS NULL
                  AND next_attempt_at <= now()
                  AND (lease_until IS NULL OR lease_until < now())
                  AND (
                    @lane = 'all'
                    OR (@lane = 'money' AND event_type = ANY(@money_event_types))
                    OR (@lane = 'auxiliary' AND NOT (event_type = ANY(@money_event_types)))
                  )
                  AND (@filter_event_types = false
                       OR event_type = ANY(@event_types)
                       OR ('demo.*' = ANY(@event_types) AND event_type LIKE 'demo.%'))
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
        cmd.Parameters.AddWithValue("lane", lane.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("money_event_types", OutboxLaneRouting.MoneyEventTypes.ToArray());
        cmd.Parameters.AddWithValue("filter_event_types", supportedEventTypes is not null);
        cmd.Parameters.AddWithValue("event_types", supportedEventTypes?.ToArray() ?? []);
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
            WHERE id = @id AND attempts = @attempts AND published_at IS NULL AND quarantined_at IS NULL AND dismissed_at IS NULL;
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
                AND dismissed_at IS NULL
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
                AND dismissed_at IS NULL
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

    public async Task<int> DeletePublishedBeforeAsync(DateTimeOffset cutoff, int batchSize, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            WITH expired AS (
                SELECT id FROM outbox_messages
                WHERE published_at < @cutoff AND quarantined_at IS NULL
                  AND lease_until IS NULL AND dismissed_at IS NULL
                ORDER BY published_at, id
                LIMIT @limit FOR UPDATE SKIP LOCKED
            )
            DELETE FROM outbox_messages m USING expired WHERE m.id = expired.id;
            """, connection);
        cmd.Parameters.AddWithValue("cutoff", cutoff);
        cmd.Parameters.AddWithValue("limit", Math.Clamp(batchSize, 1, 1000));
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<long> GetBacklogCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM outbox_messages WHERE published_at IS NULL AND dismissed_at IS NULL;",
            connection);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt64(result);
    }

    public async Task<long> GetQuarantinedCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM outbox_messages WHERE published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL;", connection);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<IReadOnlyDictionary<string, long>> GetQuarantinedCountsByGroupAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT CASE
                     WHEN event_type = ANY(@money_event_types) THEN 'money'
                     WHEN event_type LIKE 'identity.%'
                       OR event_type IN ('ticket.issued', 'payment.late_success_refund_pending') THEN 'notification'
                     ELSE 'other'
                   END AS event_group,
                   COUNT(*)
            FROM outbox_messages
            WHERE published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL
            GROUP BY event_group;
            """, connection);
        var counts = new Dictionary<string, long> { ["money"] = 0, ["notification"] = 0, ["other"] = 0 };
        cmd.Parameters.AddWithValue("money_event_types", OutboxLaneRouting.MoneyEventTypes.ToArray());
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) counts[reader.GetString(0)] = reader.GetInt64(1);
        return counts;
    }

    public async Task<double> GetOldestPendingAgeSecondsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT COALESCE(EXTRACT(EPOCH FROM now() - MIN(occurred_at)), 0) FROM outbox_messages WHERE published_at IS NULL AND quarantined_at IS NULL AND dismissed_at IS NULL;",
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
            WHERE published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL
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
        => await ReplayQuarantinedAsync(id, "legacy", "Legacy replay call", cancellationToken);

    public async Task<bool> ReplayQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages
            SET attempts = 0, next_attempt_at = now(), lease_until = NULL,
                quarantined_at = NULL, quarantine_reason = NULL, last_error = NULL
            WHERE id = @id AND published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL;
            """, connection, tx);
        cmd.Parameters.AddWithValue("id", id);
        if (await cmd.ExecuteNonQueryAsync(cancellationToken) != 1) return false;
        await InsertAdminActionAsync(connection, tx, id, "replay", actor, reason, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DismissQuarantinedAsync(Guid id, string actor, string reason, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE outbox_messages SET dismissed_at = now(), lease_until = NULL
            WHERE id = @id AND published_at IS NULL AND quarantined_at IS NOT NULL AND dismissed_at IS NULL;
            """, connection, tx);
        cmd.Parameters.AddWithValue("id", id);
        if (await cmd.ExecuteNonQueryAsync(cancellationToken) != 1) return false;
        await InsertAdminActionAsync(connection, tx, id, "dismiss", actor, reason, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<OutboxAdminAction>> ListAdminActionsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, message_id, action, actor, reason, at
            FROM outbox_admin_actions WHERE message_id = @id ORDER BY at, id;
            """, connection);
        cmd.Parameters.AddWithValue("id", id);
        var actions = new List<OutboxAdminAction>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            actions.Add(new OutboxAdminAction(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc))));
        }
        return actions;
    }

    private static async Task InsertAdminActionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid messageId, string action, string actor, string reason, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO outbox_admin_actions (id, message_id, action, actor, reason, at)
            VALUES (@id, @message_id, @action, @actor, @reason, now());
            """, connection, transaction);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("action", action);
        cmd.Parameters.AddWithValue("actor", actor);
        cmd.Parameters.AddWithValue("reason", reason);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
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
    public static readonly Counter<long> Written = Meter.CreateCounter<long>("outbox_written_total",
        description: "Successful inserts; caller-owned transactions may subsequently roll back");
    public static readonly Counter<long> Published = Meter.CreateCounter<long>("outbox_published_total");
    public static readonly Counter<long> Failed = Meter.CreateCounter<long>("outbox_failed_total");
    public static readonly Counter<long> RetentionDeleted = Meter.CreateCounter<long>("outbox_retention_deleted_total");
    public static readonly Counter<long> RetentionErrors = Meter.CreateCounter<long>("outbox_retention_error_total");
    public static readonly Histogram<double> RetentionDuration = Meter.CreateHistogram<double>("outbox_retention_duration", "s");
    public static readonly ObservableGauge<long> Backlog = Meter.CreateObservableGauge(
        "outbox_backlog",
        () => _backlogObserver?.Invoke() ?? 0,
        description: "Unpublished outbox messages, including quarantined messages");
    public static readonly ObservableGauge<long> Quarantined = Meter.CreateObservableGauge(
        "outbox_quarantined_count",
        ObserveQuarantinedCounts,
        description: "Unpublished outbox messages in quarantine");
    public static readonly ObservableGauge<double> OldestPendingAge = Meter.CreateObservableGauge(
        "outbox_oldest_pending_age",
        () => _oldestPendingAgeObserver?.Invoke() ?? 0,
        unit: "s",
        description: "Age in seconds of the oldest retryable outbox message");

    private static Func<long>? _backlogObserver;
    private static Func<long>? _quarantinedObserver;
    private static Func<IReadOnlyDictionary<string, long>>? _quarantinedGroupObserver;
    private static Func<double>? _oldestPendingAgeObserver;

    public static void SetBacklogObserver(Func<long> observer) => _backlogObserver = observer;
    public static void SetQuarantinedObserver(Func<long> observer) => _quarantinedObserver = observer;
    public static void SetQuarantinedGroupObserver(Func<IReadOnlyDictionary<string, long>> observer) =>
        _quarantinedGroupObserver = observer;
    public static void SetOldestPendingAgeObserver(Func<double> observer) => _oldestPendingAgeObserver = observer;

    private static IEnumerable<Measurement<long>> ObserveQuarantinedCounts()
    {
        var counts = _quarantinedGroupObserver?.Invoke();
        if (counts is null)
        {
            yield return new Measurement<long>(
                _quarantinedObserver?.Invoke() ?? 0,
                new KeyValuePair<string, object?>("group", "other"));
            yield break;
        }

        foreach (var (group, count) in counts)
        {
            yield return new Measurement<long>(count, new KeyValuePair<string, object?>("group", group));
        }
    }
}

public static class OutboxWorkerMetrics
{
    private sealed record WorkerState(bool Enabled, double LastPollTimestamp);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<OutboxLane, WorkerState> Workers = new();

    public static readonly ObservableGauge<long> Enabled = OutboxMetrics.Meter.CreateObservableGauge(
        "outbox_worker_enabled",
        () => Observe(state => state.Enabled ? 1L : 0L),
        description: "Whether the outbox worker lane is enabled");

    public static readonly ObservableGauge<double> LastPollTimestamp = OutboxMetrics.Meter.CreateObservableGauge(
        "outbox_worker_last_poll_timestamp_seconds",
        () => Observe(state => state.LastPollTimestamp),
        description: "Unix timestamp of the last successful outbox poll or lease heartbeat by lane");

    public static void SetEnabled(OutboxLane lane, bool enabled) =>
        Workers.AddOrUpdate(lane, new WorkerState(enabled, 0), (_, state) => state with { Enabled = enabled });

    public static void MarkPolled(OutboxLane lane) => Workers.AddOrUpdate(
        lane,
        new WorkerState(true, DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        (_, state) => state with { LastPollTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });

    private static IEnumerable<Measurement<T>> Observe<T>(Func<WorkerState, T> select) where T : struct
    {
        foreach (var (lane, state) in Workers)
        {
            yield return new Measurement<T>(
                select(state),
                new KeyValuePair<string, object?>("lane", lane.ToString().ToLowerInvariant()));
        }
    }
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
