using System.Collections.Concurrent;
using System.Text.Json;
using Npgsql;
using Ticketing.Infrastructure.Auditing;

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

public sealed class IdentityAuditLogWriter : PostgresAuditLogWriterBase
{
    protected override string TableName => "audit_logs";

    public IdentityAuditLogWriter(string? connectionString) : base(connectionString)
    {
    }

    public IdentityAuditLogWriter(IConfiguration configuration)
        : base(configuration.GetConnectionString("Postgres"))
    {
    }
}

/// <summary>Postgres audit store backed by the audit_logs table, using Infrastructure IAuditLogWriter.</summary>
public sealed class PostgresAuditLogService : IAuditLogService
{
    private readonly IAuditLogWriter _writer;

    public PostgresAuditLogService(IAuditLogWriter writer)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
    }

    public PostgresAuditLogService(IConfiguration configuration)
        : this(new IdentityAuditLogWriter(configuration))
    {
    }

    public Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        var infraEntry = MapToInfraEntry(entry);
        return _writer.WriteAsync(infraEntry, cancellationToken);
    }

    public Task WriteInTransactionAsync(AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        var infraEntry = MapToInfraEntry(entry);
        return _writer.WriteInTransactionAsync(infraEntry, connection, transaction, cancellationToken);
    }

    private static Ticketing.Infrastructure.Auditing.AuditLogEntry MapToInfraEntry(AuditLogEntry entry)
    {
        AuditMetadata? metadata = null;
        if (!string.IsNullOrWhiteSpace(entry.MetadataJson))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(entry.MetadataJson, SharedAuditJsonOptions.Default);
                if (dict != null)
                {
                    metadata = new AuditMetadata(dict);
                }
            }
            catch
            {
                metadata = AuditMetadata.From(("raw", entry.MetadataJson));
            }
        }

        return new Ticketing.Infrastructure.Auditing.AuditLogEntry(
            entry.Id,
            entry.ActorUserId,
            entry.Action,
            entry.TargetType,
            entry.TargetId,
            metadata,
            entry.IpAddress,
            entry.UserAgent,
            entry.CreatedAt);
    }
}