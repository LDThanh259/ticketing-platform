using System.Collections.Concurrent;
using System.Text.Json;
using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Một dòng audit cho các hành động hiếm nhưng cần truy vết ngay: lock/unlock/
/// ban/unban/disable/enable user, assign/remove role, assign/remove permission,
/// revoke-sessions. Được ghi ĐỒNG BỘ (không qua outbox): với Postgres trong cùng
/// transaction với mutation để không mất log nếu commit thành công.
/// </summary>
public sealed record AuditLogEntry(
    Guid Id,
    Guid? ActorUserId,
    string Action,
    string? TargetType,
    string? TargetId,
    string? MetadataJson,
    string? IpAddress,
    string? UserAgent,
    DateTime CreatedAt)
{
    /// <summary>Factory cho các action hướng tới user (mọi action hiện tại).</summary>
    public static AuditLogEntry ForUser(Guid? actorUserId, string action, Guid userId, string? metadataJson = null) =>
        new(Guid.NewGuid(), actorUserId, action, "user", userId.ToString("N"), metadataJson, null, null, DateTime.UtcNow);
}

/// <summary>Helper tạo metadata JSON cho AuditLogEntry.</summary>
public static class AuditLog
{
    public static string Metadata(params (string Key, object? Value)[] fields) =>
        JsonSerializer.Serialize(fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal));
}

public interface IAuditLogService
{
    Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Ghi audit trong transaction Postgres đang mở (dùng cho cùng-transaction).</summary>
    Task WriteInTransactionAsync(AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default);
}

/// <summary>In-memory audit store cho tests và môi trường không có Postgres.</summary>
public sealed class InMemoryAuditLogService : IAuditLogService
{
    private readonly ConcurrentQueue<AuditLogEntry> _entries = new();

    public IReadOnlyList<AuditLogEntry> Entries => _entries.ToArray();

    public Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }

    public Task WriteInTransactionAsync(AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }
}

/// <summary>Postgres audit store backed by the audit_logs table.</summary>
public sealed class PostgresAuditLogService(IConfiguration configuration) : IAuditLogService
{
    public async Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await InsertAsync(entry, connection, null, cancellationToken);
    }

    public Task WriteInTransactionAsync(AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default) =>
        InsertAsync(entry, connection, transaction, cancellationToken);

    private static async Task InsertAsync(
        AuditLogEntry entry,
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (
                id, actor_user_id, action, target_type, target_id,
                metadata_json, ip_address, user_agent, created_at)
            VALUES (@id, @actor, @action, @target_type, @target_id,
                    @metadata, @ip, @ua, now());
            """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", entry.Id);
        cmd.Parameters.AddWithValue("actor", (object?)entry.ActorUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("action", entry.Action);
        cmd.Parameters.AddWithValue("target_type", (object?)entry.TargetType ?? DBNull.Value);
        cmd.Parameters.AddWithValue("target_id", (object?)entry.TargetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("metadata", (object?)entry.MetadataJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ip", (object?)entry.IpAddress ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ua", (object?)entry.UserAgent ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}