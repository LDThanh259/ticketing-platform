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
    private readonly InMemoryUserStore? _users;

    public InMemoryUserPermissionService(InMemoryRbacStore store, Lazy<IPermissionCache>? cache = null, IAuditLogService? audit = null, InMemoryUserStore? users = null)
    {
        _store = store;
        _cache = cache;
        _audit = audit;
        _users = users;
    }

    public Task AssignAsync(Guid userId, Guid permissionId, Guid? orgId, string effect, Guid? assignedBy, CancellationToken cancellationToken = default)
    {
        if (effect is not ("allow" or "deny"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Effect must be 'allow' or 'deny'.");
        }
        if (orgId is { } organizationId) RbacGuard.EnsureOrganizationActive(_store, organizationId);

        if (!_store.KnownUsers.ContainsKey(userId))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }

        if (!_store.Permissions.ContainsKey(permissionId))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        }

        var scope = _store.Permissions[permissionId].Scope;
        if (scope is not ("global" or "organization" or "both")
            || (scope == "global" && orgId is not null)
            || (scope == "organization" && orgId is null))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope does not match assignment scope.");

        lock (_store)
        {
            var wasActiveOwner = false;
            if (orgId is { } organization)
            {
                RbacGuard.EnsureOrganizationActive(_store, organization);
                RbacGuard.EnsureNotLeftMember(_store, organization, userId);
                if ((scope is "organization" or "both")
                    && _store.Permissions[permissionId].Key == OrganizationOwnerGuard.OwnerPermission
                    && effect == "deny"
                    && OrganizationOwnerGuard.IsActiveOwner(_store, organization, userId, _users))
                    wasActiveOwner = true;
            }

            var overrides = _store.UserPermissionsByUser.GetOrAdd(userId, _ => new System.Collections.Concurrent.ConcurrentDictionary<(Guid PermissionId, Guid? OrgId), InMemoryRbacStore.UserPermissionRow>());
            var key = (permissionId, orgId);
            var hadPrevious = overrides.TryGetValue(key, out var previous);
            overrides[(permissionId, orgId)] = new InMemoryRbacStore.UserPermissionRow(Guid.NewGuid(), userId, permissionId, orgId, effect, assignedBy, DateTime.UtcNow);
            try
            {
                if (wasActiveOwner && orgId is { } scopedOrg)
                    OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(_store, scopedOrg, users: _users);
            }
            catch
            {
                if (hadPrevious)
                    overrides[key] = previous!;
                else
                    overrides.TryRemove(key, out _);
                throw;
            }
        }

        _audit?.WriteAsync(
            AuditLogEntry.ForUser(assignedBy, "permission.assign", userId,
                AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId), ("effect", effect))),
            cancellationToken);
        _cache?.Value.InvalidateUserAsync(userId);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid userId, Guid permissionId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null)
    {
        InMemoryRbacStore.UserPermissionRow? removed = null;
        lock (_store)
        {
            if (_store.UserPermissionsByUser.TryGetValue(userId, out var overrides)
                && overrides.TryGetValue((permissionId, orgId), out var existing))
            {
                var wasActiveOwner = orgId is { } organization
                    && _store.Permissions.TryGetValue(permissionId, out var permission)
                    && permission.Key == OrganizationOwnerGuard.OwnerPermission
                    && existing.Effect == "allow"
                    && OrganizationOwnerGuard.IsActiveOwner(_store, organization, userId, _users);

                if (overrides.TryRemove((permissionId, orgId), out removed) && wasActiveOwner && orgId is { } scopedOrg)
                {
                    try
                    {
                        OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(_store, scopedOrg, users: _users);
                    }
                    catch
                    {
                        overrides.TryAdd((permissionId, orgId), removed!);
                        removed = null;
                        throw;
                    }
                }
            }
        }

        if (removed is not null)
            _audit?.WriteAsync(AuditLogEntry.ForUser(removedBy, "permission.remove", userId,
                AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId), ("effect", removed.Effect))), cancellationToken);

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
        await RbacGuard.EnsurePermissionScopeAsync(connection, transaction, permissionId, orgId, cancellationToken);
        await RbacGuard.LockUserAsync(connection, transaction, userId, cancellationToken);
        Guid? ownerOrganization = null;
        if (orgId is { } organization)
        {
            await OrganizationOwnerGuard.LockOrganizationAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureOrganizationActiveAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureNotLeftMemberAsync(connection, transaction, organization, userId, cancellationToken);
        }
        await RbacGuard.EnsurePermissionExistsAsync(connection, transaction, permissionId, cancellationToken);

        if (orgId is { } scopedOrg && effect == "deny"
            && await IsOwnerPermissionAsync(connection, transaction, permissionId, cancellationToken)
            && await OrganizationOwnerGuard.IsActiveOwnerAsync(connection, transaction, scopedOrg, userId, cancellationToken))
            ownerOrganization = scopedOrg;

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

        if (ownerOrganization is { } scopedOrganization)
            await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, scopedOrganization, null, cancellationToken);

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
        await RbacGuard.LockUserAsync(connection, transaction, userId, cancellationToken);
        Guid? ownerOrganization = null;
        string? effect = null;
        if (orgId is { } organization)
        {
            await OrganizationOwnerGuard.LockOrganizationAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureOrganizationActiveAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureNotLeftMemberAsync(connection, transaction, organization, userId, cancellationToken);
        }
        await RbacGuard.EnsurePermissionScopeAsync(connection, transaction, permissionId, orgId, cancellationToken);
        string? permissionKey;
        await using (var current = new NpgsqlCommand(
            "SELECT up.effect,p.key FROM user_permissions up JOIN permissions p ON p.id=up.permission_id WHERE up.user_id=@user AND up.permission_id=@perm AND up.org_id IS NOT DISTINCT FROM @org FOR UPDATE OF up;",
            connection, transaction))
        {
            current.Parameters.AddWithValue("user", userId);
            current.Parameters.AddWithValue("perm", permissionId);
            current.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
            await using var reader = await current.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                effect = reader.GetString(0);
                permissionKey = reader.GetString(1);
            }
            else permissionKey = null;
        }
        if (orgId is { } scopedOrg && permissionKey == OrganizationOwnerGuard.OwnerPermission && effect == "allow"
            && await OrganizationOwnerGuard.IsActiveOwnerAsync(connection, transaction, scopedOrg, userId, cancellationToken))
            ownerOrganization = scopedOrg;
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

        if (deleted > 0 && ownerOrganization is { } scopedOrganization)
            await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, scopedOrganization, null, cancellationToken);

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

    private static async Task<bool> IsOwnerPermissionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid permissionId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT key='identity.roles.manage.org' FROM permissions WHERE id=@id;", connection, transaction);
        cmd.Parameters.AddWithValue("id", permissionId);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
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
