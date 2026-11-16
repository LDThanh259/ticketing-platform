using System.Collections.Concurrent;
using Npgsql;

namespace Ticketing.Infrastructure.Inbox;

public interface IInboxRepository
{
    Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default);
    Task MarkProcessedAsync(
        string consumer, string messageId, string? resultHash,
        NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken = default) =>
        MarkProcessedAsync(consumer, messageId, resultHash, cancellationToken);
    Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default);
    Task<bool> TryClaimInTransactionAsync(
        string consumer, string messageId, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default) => Task.FromResult(true);
    async Task<Guid?> TryClaimProcessingAsync(string consumer, string messageId, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        if (await IsProcessedAsync(consumer, messageId, cancellationToken)) return null;
        return Guid.NewGuid();
    }
    async Task<bool> CompleteProcessingAsync(string consumer, string messageId, Guid claimToken, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        await MarkProcessedAsync(consumer, messageId, resultHash, cancellationToken);
        return true;
    }
    Task ReleaseProcessingClaimAsync(string consumer, string messageId, Guid claimToken, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class InMemoryInboxRepository : IInboxRepository
{
    private readonly ConcurrentDictionary<string, byte> _processed = new();
    private readonly ConcurrentDictionary<string, (Guid Token, DateTimeOffset Until)> _claims = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        var key = $"{consumer}:{messageId}";
        _processed[key] = 1;
        _claims.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_processed.ContainsKey($"{consumer}:{messageId}"));

    public async Task<Guid?> TryClaimProcessingAsync(string consumer, string messageId, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        var key = $"{consumer}:{messageId}";
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_processed.ContainsKey(key)) return null;
            var now = DateTimeOffset.UtcNow;
            if (_claims.TryGetValue(key, out var existing) && existing.Until > now) return null;
            var token = Guid.NewGuid();
            _claims[key] = (token, now + lease);
            return token;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> CompleteProcessingAsync(string consumer, string messageId, Guid claimToken, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        var key = $"{consumer}:{messageId}";
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_processed.ContainsKey(key)) return true;
            if (!_claims.TryGetValue(key, out var claim) || claim.Token != claimToken) return false;
            _processed[key] = 1;
            _claims.TryRemove(key, out _);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task ReleaseProcessingClaimAsync(string consumer, string messageId, Guid claimToken, CancellationToken cancellationToken = default)
    {
        var key = $"{consumer}:{messageId}";
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_claims.TryGetValue(key, out var claim) && claim.Token == claimToken)
                _claims.TryRemove(key, out _);
        }
        finally { _gate.Release(); }
    }
}

public sealed class PostgresInboxRepository(IConfiguration configuration) : IInboxRepository
{
    public async Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await MarkProcessedAsync(consumer, messageId, resultHash, connection, null, cancellationToken);
    }

    public async Task MarkProcessedAsync(
        string consumer, string messageId, string? resultHash,
        NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken = default)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO inbox_messages (consumer, message_id, processed_at, result_hash, lease_until, claim_token)
            VALUES (@consumer, @message_id, now(), @result_hash, NULL, NULL)
            ON CONFLICT (consumer, message_id) DO UPDATE
            SET processed_at = COALESCE(inbox_messages.processed_at, EXCLUDED.processed_at),
                result_hash = COALESCE(EXCLUDED.result_hash, inbox_messages.result_hash),
                lease_until = NULL,
                claim_token = NULL;
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("result_hash", (object?)resultHash ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT 1 FROM inbox_messages
            WHERE consumer = @consumer AND message_id = @message_id AND processed_at IS NOT NULL
            LIMIT 1;
            """,
            connection);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }

    public async Task<bool> TryClaimInTransactionAsync(
        string consumer, string messageId, NpgsqlConnection connection, NpgsqlTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO inbox_messages (consumer, message_id, processed_at, lease_until, claim_token)
            VALUES (@consumer, @message_id, NULL, NULL, NULL)
            ON CONFLICT (consumer, message_id) DO NOTHING;
            """, connection, transaction);
        insert.Parameters.AddWithValue("consumer", consumer);
        insert.Parameters.AddWithValue("message_id", messageId);
        if (await insert.ExecuteNonQueryAsync(cancellationToken) == 1) return true;

        await using var existing = new NpgsqlCommand(
            """
            SELECT processed_at FROM inbox_messages
            WHERE consumer = @consumer AND message_id = @message_id
            FOR UPDATE;
            """, connection, transaction);
        existing.Parameters.AddWithValue("consumer", consumer);
        existing.Parameters.AddWithValue("message_id", messageId);
        if (await existing.ExecuteScalarAsync(cancellationToken) is DateTime) return false;

        throw new InvalidOperationException("Inbox message has an unfinished processing claim.");
    }

    public async Task<Guid?> TryClaimProcessingAsync(string consumer, string messageId, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        var token = Guid.NewGuid();
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO inbox_messages (consumer, message_id, processed_at, lease_until, claim_token)
            VALUES (@consumer, @message_id, NULL, now() + make_interval(secs => @lease_seconds), @claim_token)
            ON CONFLICT (consumer, message_id) DO UPDATE
            SET lease_until = now() + make_interval(secs => @lease_seconds), claim_token = @claim_token
            WHERE inbox_messages.processed_at IS NULL
              AND (inbox_messages.lease_until IS NULL OR inbox_messages.lease_until <= now())
            RETURNING claim_token;
            """, connection);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("lease_seconds", Math.Max(lease.TotalSeconds, 1));
        cmd.Parameters.AddWithValue("claim_token", token);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is Guid acquired ? acquired : null;
    }

    public async Task<bool> CompleteProcessingAsync(string consumer, string messageId, Guid claimToken, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE inbox_messages
            SET processed_at = now(), result_hash = @result_hash, lease_until = NULL, claim_token = NULL
            WHERE consumer = @consumer AND message_id = @message_id
              AND claim_token = @claim_token AND processed_at IS NULL;
            """, connection);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("claim_token", claimToken);
        cmd.Parameters.AddWithValue("result_hash", (object?)resultHash ?? DBNull.Value);
        if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 1) return true;
        return await IsProcessedAsync(consumer, messageId, cancellationToken);
    }

    public async Task ReleaseProcessingClaimAsync(string consumer, string messageId, Guid claimToken, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE inbox_messages SET lease_until = NULL, claim_token = NULL
            WHERE consumer = @consumer AND message_id = @message_id
              AND claim_token = @claim_token AND processed_at IS NULL;
            """, connection);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        cmd.Parameters.AddWithValue("claim_token", claimToken);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var cs = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(cs))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required for PostgresInboxRepository.");
        }

        var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
