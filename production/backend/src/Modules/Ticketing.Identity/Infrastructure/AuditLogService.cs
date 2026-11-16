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

    Task<PagedResult<AuditLogEntry>> QueryAsync(
        string? action = null,
        Guid? actorUserId = null,
        string? targetType = null,
        string? targetId = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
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

    public Task<PagedResult<AuditLogEntry>> QueryAsync(
        string? action = null,
        Guid? actorUserId = null,
        string? targetType = null,
        string? targetId = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _entries.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(e => string.Equals(e.Action, action, StringComparison.OrdinalIgnoreCase));
        }
        if (actorUserId.HasValue)
        {
            query = query.Where(e => e.ActorUserId == actorUserId.Value);
        }
        if (!string.IsNullOrWhiteSpace(targetType))
        {
            query = query.Where(e => string.Equals(e.TargetType, targetType, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            query = query.Where(e => string.Equals(e.TargetId, targetId, StringComparison.OrdinalIgnoreCase));
        }

        var list = query.OrderByDescending(e => e.CreatedAt).ToList();
        var total = list.Count;
        var paged = list.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return Task.FromResult(new PagedResult<AuditLogEntry>(paged, total, page, pageSize));
    }
}

public sealed class IdentityAuditLogWriter : PostgresAuditLogWriterBase
{
    protected override string TableName => "identity.audit_logs";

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
    private readonly string? _connectionString;

    public PostgresAuditLogService(IAuditLogWriter writer, string? connectionString = null)
    {
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _connectionString = connectionString;
    }

    public PostgresAuditLogService(IConfiguration configuration)
        : this(new IdentityAuditLogWriter(configuration), configuration.GetConnectionString("Postgres"))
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

    public async Task<PagedResult<AuditLogEntry>> QueryAsync(
        string? action = null,
        Guid? actorUserId = null,
        string? targetType = null,
        string? targetId = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return PagedResult<AuditLogEntry>.Empty(page, pageSize);
        }

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var whereClauses = new List<string>();
        var parameters = new List<NpgsqlParameter>();

        if (!string.IsNullOrWhiteSpace(action))
        {
            whereClauses.Add("action = @action");
            parameters.Add(new NpgsqlParameter("action", action));
        }
        if (actorUserId.HasValue)
        {
            whereClauses.Add("actor_user_id = @actor_user_id");
            parameters.Add(new NpgsqlParameter("actor_user_id", actorUserId.Value));
        }
        if (!string.IsNullOrWhiteSpace(targetType))
        {
            whereClauses.Add("target_type = @target_type");
            parameters.Add(new NpgsqlParameter("target_type", targetType));
        }
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            whereClauses.Add("target_id = @target_id");
            parameters.Add(new NpgsqlParameter("target_id", targetId));
        }

        var whereSql = whereClauses.Count > 0 ? "WHERE " + string.Join(" AND ", whereClauses) : string.Empty;

        var countSql = $"SELECT COUNT(*) FROM audit_logs {whereSql}";
        await using var countCmd = new NpgsqlCommand(countSql, conn);
        countCmd.Parameters.AddRange(parameters.ToArray());
        var totalCount = Convert.ToInt64(await countCmd.ExecuteScalarAsync(cancellationToken));

        var dataSql = $@"
SELECT id, actor_user_id, action, target_type, target_id, metadata_json, ip_address, user_agent, created_at
FROM audit_logs {whereSql}
ORDER BY created_at DESC
LIMIT @limit OFFSET @offset";

        await using var dataCmd = new NpgsqlCommand(dataSql, conn);
        dataCmd.Parameters.AddRange(parameters.ToArray());
        dataCmd.Parameters.AddWithValue("limit", pageSize);
        dataCmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);

        var items = new List<AuditLogEntry>();
        await using var reader = await dataCmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new AuditLogEntry(
                reader.GetGuid(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetDateTime(8)));
        }

        return new PagedResult<AuditLogEntry>(items, totalCount, page, pageSize);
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