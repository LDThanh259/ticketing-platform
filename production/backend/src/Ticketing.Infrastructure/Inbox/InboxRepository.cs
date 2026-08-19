using System.Collections.Concurrent;
using Npgsql;

namespace Ticketing.Infrastructure.Inbox;

public interface IInboxRepository
{
    Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default);
    Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default);
}

public sealed class InMemoryInboxRepository : IInboxRepository
{
    private readonly ConcurrentDictionary<string, byte> _processed = new();

    public Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        _processed[$"{consumer}:{messageId}"] = 1;
        return Task.CompletedTask;
    }

    public Task<bool> IsProcessedAsync(string consumer, string messageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_processed.ContainsKey($"{consumer}:{messageId}"));
}

public sealed class PostgresInboxRepository(IConfiguration configuration) : IInboxRepository
{
    public async Task MarkProcessedAsync(string consumer, string messageId, string? resultHash = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO inbox_messages (consumer, message_id, processed_at, result_hash)
            VALUES (@consumer, @message_id, now(), @result_hash)
            ON CONFLICT (consumer, message_id) DO NOTHING;
            """,
            connection);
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
            WHERE consumer = @consumer AND message_id = @message_id
            LIMIT 1;
            """,
            connection);
        cmd.Parameters.AddWithValue("consumer", consumer);
        cmd.Parameters.AddWithValue("message_id", messageId);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is not null;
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
