using Npgsql;

namespace Ticketing.Identity.Infrastructure;

public interface IUserPermissionService
{
    /// <summary>
    /// Upsert permission effect tại scope (global hoặc org). Audit "permission.assign"
    /// ghi mỗi lần gọi (upsert luôn chạy); "permission.remove" chỉ ghi khi thực sự xoá.
    /// </summary>
    Task AssignAsync(Guid userId, Guid permissionId, Guid? orgId, string effect, Guid? assignedBy, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid userId, Guid permissionId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null);
    Task<IReadOnlyList<UserPermissionAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserPermissionAssignment>> ListAtScopeAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default);
}

public sealed class InMemoryUserPermissionService : IUserPermissionService
{
    private readonly InMemoryRbacStore _store;
    private readonly Lazy<IPermissionCache>? _cache;
    private readonly IAuditLogService? _audit;

    public InMemoryUserPermissionService(InMemoryRbacStore store, Lazy<IPermissionCache>? cache = null, IAuditLogService? audit = null)
    {
        _store = store;
        _cache = cache;
        _audit = audit;
    }

    public Task AssignAsync(Guid userId, Guid permissionId, Guid? orgId, string effect, Guid? assignedBy, CancellationToken cancellationToken = default)
    {
        if (effect is not ("allow" or "deny"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Effect must be 'allow' or 'deny'.");
        }
        if (orgId is { } organization) RbacGuard.EnsureOrganizationActive(_store, organization);

        if (!_store.KnownUsers.ContainsKey(userId))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }

        if (!_store.Permissions.ContainsKey(permissionId))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        }

        var overrides = _store.UserPermissionsByUser.GetOrAdd(userId, _ => new System.Collections.Concurrent.ConcurrentDictionary<(Guid PermissionId, Guid? OrgId), InMemoryRbacStore.UserPermissionRow>());
        overrides[(permissionId, orgId)] = new InMemoryRbacStore.UserPermissionRow(Guid.NewGuid(), userId, permissionId, orgId, effect, assignedBy, DateTime.UtcNow);

        _audit?.WriteAsync(
            AuditLogEntry.ForUser(assignedBy, "permission.assign", userId,
                AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId), ("effect", effect))),
            cancellationToken);
        _cache?.Value.InvalidateUserAsync(userId);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid userId, Guid permissionId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null)
    {
        if (_store.UserPermissionsByUser.TryGetValue(userId, out var overrides)
            && overrides.TryRemove((permissionId, orgId), out _))
        {
            _audit?.WriteAsync(
                AuditLogEntry.ForUser(removedBy, "permission.remove", userId,
                    AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId))),
                cancellationToken);
        }

        _cache?.Value.InvalidateUserAsync(userId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<UserPermissionAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var result = new List<UserPermissionAssignment>();
        if (_store.UserPermissionsByUser.TryGetValue(userId, out var overrides))
        {
            foreach (var row in overrides.Values.OrderBy(r => r.AssignedAt))
            {
                if (!_store.Permissions.TryGetValue(row.PermissionId, out var perm))
                {
                    continue;
                }

                result.Add(new UserPermissionAssignment(row.UserId, row.PermissionId, row.OrgId, perm.Key, row.Effect, row.AssignedBy, row.AssignedAt));
            }
        }

        return Task.FromResult<IReadOnlyList<UserPermissionAssignment>>(result);
    }

    public Task<IReadOnlyList<UserPermissionAssignment>> ListAtScopeAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var result = new List<UserPermissionAssignment>();
        if (_store.UserPermissionsByUser.TryGetValue(userId, out var overrides))
        {
            foreach (var row in overrides.Values)
            {
                if (!InMemoryRbacStore.SameScope(row.OrgId, orgId) || !_store.Permissions.TryGetValue(row.PermissionId, out var perm))
                {
                    continue;
                }

                result.Add(new UserPermissionAssignment(row.UserId, row.PermissionId, row.OrgId, perm.Key, row.Effect, row.AssignedBy, row.AssignedAt));
            }
        }

        return Task.FromResult<IReadOnlyList<UserPermissionAssignment>>(result);
    }
}

public sealed class PostgresUserPermissionService(
    IConfiguration configuration,
    Lazy<IPermissionCache>? cache = null,
    IAuditLogService? audit = null) : IUserPermissionService
{
    public async Task AssignAsync(Guid userId, Guid permissionId, Guid? orgId, string effect, Guid? assignedBy, CancellationToken cancellationToken = default)
    {
        if (effect is not ("allow" or "deny"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Effect must be 'allow' or 'deny'.");
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (orgId is { } organization) await RbacGuard.EnsureOrganizationActiveAsync(connection, transaction, organization, cancellationToken);
        await RbacGuard.EnsureUserExistsAsync(connection, transaction, userId, cancellationToken);
        await RbacGuard.EnsurePermissionExistsAsync(connection, transaction, permissionId, cancellationToken);

        await using var cmd = new NpgsqlCommand(
            orgId is null
                ? """
                  INSERT INTO user_permissions (id, user_id, permission_id, org_id, effect, assigned_by, assigned_at, row_version)
                  VALUES (@id, @user, @perm, NULL, @effect, @assigned_by, now(), 1)
                  ON CONFLICT (user_id, permission_id) WHERE org_id IS NULL
                  DO UPDATE SET effect = EXCLUDED.effect,
                                assigned_by = EXCLUDED.assigned_by,
                                assigned_at = now(),
                                row_version = user_permissions.row_version + 1;
                  """
                : """
                  INSERT INTO user_permissions (id, user_id, permission_id, org_id, effect, assigned_by, assigned_at, row_version)
                  VALUES (@id, @user, @perm, @org, @effect, @assigned_by, now(), 1)
                  ON CONFLICT (user_id, permission_id, org_id) WHERE org_id IS NOT NULL
                  DO UPDATE SET effect = EXCLUDED.effect,
                                assigned_by = EXCLUDED.assigned_by,
                                assigned_at = now(),
                                row_version = user_permissions.row_version + 1;
                  """,
            connection, transaction);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("perm", permissionId);
        cmd.Parameters.AddWithValue("effect", effect);
        cmd.Parameters.AddWithValue("assigned_by", (object?)assignedBy ?? DBNull.Value);
        if (orgId is not null)
        {
            cmd.Parameters.AddWithValue("org", orgId.Value);
        }

        await cmd.ExecuteNonQueryAsync(cancellationToken);

        if (audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(assignedBy, "permission.assign", userId,
                    AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId), ("effect", effect))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(userId);
    }

    public async Task RemoveAsync(Guid userId, Guid permissionId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int deleted;
        await using (var del = new NpgsqlCommand(
            """
            DELETE FROM user_permissions
            WHERE user_id = @user AND permission_id = @perm AND org_id IS NOT DISTINCT FROM @org;
            """,
            connection, transaction))
        {
            del.Parameters.AddWithValue("user", userId);
            del.Parameters.AddWithValue("perm", permissionId);
            del.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
            deleted = await del.ExecuteNonQueryAsync(cancellationToken);
        }

        if (deleted > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(removedBy, "permission.remove", userId,
                    AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(userId);
    }

    public async Task<IReadOnlyList<UserPermissionAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT up.user_id, up.permission_id, up.org_id, p.key, up.effect, up.assigned_by, up.assigned_at
            FROM user_permissions up
            JOIN permissions p ON p.id = up.permission_id
            WHERE up.user_id = @user
            ORDER BY p.key;
            """,
            connection);
        cmd.Parameters.AddWithValue("user", userId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var result = new List<UserPermissionAssignment>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(ReadAssignment(reader));
        }

        return result;
    }

    public async Task<IReadOnlyList<UserPermissionAssignment>> ListAtScopeAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT up.user_id, up.permission_id, up.org_id, p.key, up.effect, up.assigned_by, up.assigned_at
            FROM user_permissions up
            JOIN permissions p ON p.id = up.permission_id
            WHERE up.user_id = @user AND up.org_id IS NOT DISTINCT FROM @org
            ORDER BY p.key;
            """,
            connection);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var result = new List<UserPermissionAssignment>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(ReadAssignment(reader));
        }

        return result;
    }

    private static UserPermissionAssignment ReadAssignment(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("user_id")),
        reader.GetGuid(reader.GetOrdinal("permission_id")),
        reader.IsDBNull(reader.GetOrdinal("org_id")) ? null : reader.GetGuid(reader.GetOrdinal("org_id")),
        reader.GetString(reader.GetOrdinal("key")),
        reader.GetString(reader.GetOrdinal("effect")),
        reader.IsDBNull(reader.GetOrdinal("assigned_by")) ? null : reader.GetGuid(reader.GetOrdinal("assigned_by")),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("assigned_at"))));
}
