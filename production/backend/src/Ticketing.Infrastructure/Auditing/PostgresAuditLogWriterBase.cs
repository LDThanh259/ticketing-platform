using System.Text.Json;
using Npgsql;

namespace Ticketing.Infrastructure.Auditing;

public abstract class PostgresAuditLogWriterBase : IAuditLogWriter
{
    private readonly string? _connectionString;

    protected abstract string TableName { get; }

    protected PostgresAuditLogWriterBase(string? connectionString = null)
    {
        _connectionString = connectionString;
    }

    public virtual async Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException($"Connection string for {GetType().Name} is not configured.");
        }

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(ct);

        var (sql, parameters) = MapEntry(entry);
        await using var cmd = new NpgsqlCommand(sql, connection);
        cmd.Parameters.AddRange(parameters);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public virtual async Task WriteInTransactionAsync(
        AuditLogEntry entry,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        var (sql, parameters) = MapEntry(entry);
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddRange(parameters);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    protected virtual (string Sql, NpgsqlParameter[] Parameters) MapEntry(AuditLogEntry entry)
    {
        var sql = $@"
INSERT INTO {TableName} (id, actor_user_id, action, target_type, target_id, metadata_json, ip_address, user_agent, created_at)
VALUES (@id, @actor_user_id, @action, @target_type, @target_id, @metadata_json::jsonb, @ip_address, @user_agent, @created_at)";

        string? metadataJson = null;
        if (entry.Metadata?.Values != null && entry.Metadata.Values.Count > 0)
        {
            metadataJson = JsonSerializer.Serialize(entry.Metadata.Values, SharedAuditJsonOptions.Default);
        }

        var parameters = new[]
        {
            new NpgsqlParameter("@id", entry.Id),
            new NpgsqlParameter("@actor_user_id", (object?)entry.ActorUserId ?? DBNull.Value),
            new NpgsqlParameter("@action", entry.Action),
            new NpgsqlParameter("@target_type", (object?)entry.TargetType ?? DBNull.Value),
            new NpgsqlParameter("@target_id", (object?)entry.TargetId ?? DBNull.Value),
            new NpgsqlParameter("@metadata_json", (object?)metadataJson ?? DBNull.Value),
            new NpgsqlParameter("@ip_address", (object?)entry.IpAddress ?? DBNull.Value),
            new NpgsqlParameter("@user_agent", (object?)entry.UserAgent ?? DBNull.Value),
            new NpgsqlParameter("@created_at", entry.CreatedAt.UtcDateTime)
        };

        return (sql, parameters);
    }
}
