using Npgsql;

namespace Ticketing.Identity.Infrastructure;

public interface IUserRoleService
{
    Task AssignAsync(Guid userId, Guid roleId, Guid? orgId, Guid? assignedBy, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid userId, Guid roleId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null);
    Task<IReadOnlyList<UserRoleAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default);
}

public sealed class InMemoryUserRoleService : IUserRoleService
{
    private readonly InMemoryRbacStore _store;
    private readonly Lazy<IPermissionCache>? _cache;
    private readonly IAuditLogService? _audit;
    private readonly InMemoryUserStore? _users;

    public InMemoryUserRoleService(InMemoryRbacStore store, Lazy<IPermissionCache>? cache = null, IAuditLogService? audit = null, InMemoryUserStore? users = null)
    {
        _store = store;
        _cache = cache;
        _audit = audit;
        _users = users;
    }

    public Task AssignAsync(Guid userId, Guid roleId, Guid? orgId, Guid? assignedBy, CancellationToken cancellationToken = default)
    {
        if (!_store.KnownUsers.ContainsKey(userId))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }

        if (!_store.Roles.ContainsKey(roleId))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }
        var roleScope = _store.Roles[roleId].Scope;
        if (roleScope is not ("global" or "organization") || roleScope == (orgId is null ? "organization" : "global"))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role scope does not match assignment scope.");
        var assigned = false;
        lock (_store)
        {
            if (OrganizationOwnerGuard.IsOwnerRole(_store, roleId) && _users is not null && _users.Get(userId)?.Status != "active")
                throw new ConflictException(BusinessErrorCodes.Conflict, "Organization owner must be an active user.");
            if (orgId is { } organization)
            {
                RbacGuard.EnsureOrganizationActive(_store, organization);
                RbacGuard.EnsureNotLeftMember(_store, organization, userId);
            }
            var assignments = _store.UserRolesByUser.GetOrAdd(userId, _ => new System.Collections.Concurrent.ConcurrentDictionary<(Guid RoleId, Guid? OrgId), InMemoryRbacStore.UserRoleRow>());
            if (!assignments.ContainsKey((roleId, orgId)))
            {
                assignments[(roleId, orgId)] = new InMemoryRbacStore.UserRoleRow(Guid.NewGuid(), userId, roleId, orgId, assignedBy, DateTime.UtcNow);
                assigned = true;
            }
        }
        if (assigned) _audit?.WriteAsync(AuditLogEntry.ForUser(assignedBy, "role.assign", userId,
            AuditLog.Metadata(("roleId", roleId), ("orgId", orgId))), cancellationToken);

        _cache?.Value.InvalidateUserAsync(userId);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid userId, Guid roleId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null)
    {
        var removed = false;
        lock (_store)
        {
            if (_store.UserRolesByUser.TryGetValue(userId, out var assignments)
                && assignments.ContainsKey((roleId, orgId)))
            {
                var affectsOwner = OrganizationOwnerGuard.IsOwnerRole(_store, roleId)
                    || OrganizationOwnerGuard.RoleGrantsOwnerPermission(_store, roleId);
                var wasActiveOwner = orgId is { } organization
                    && affectsOwner
                    && OrganizationOwnerGuard.IsActiveOwner(_store, organization, userId, _users);

                if (assignments.TryRemove((roleId, orgId), out var removedAssignment))
                {
                    try
                    {
                        if (wasActiveOwner && orgId is { } scopedOrg)
                            OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(_store, scopedOrg, users: _users);
                        removed = true;
                    }
                    catch
                    {
                        assignments.TryAdd((roleId, orgId), removedAssignment);
                        throw;
                    }
                }
            }
        }
        if (removed) _audit?.WriteAsync(AuditLogEntry.ForUser(removedBy, "role.remove", userId,
            AuditLog.Metadata(("roleId", roleId), ("orgId", orgId))), cancellationToken);

        _cache?.Value.InvalidateUserAsync(userId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<UserRoleAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var result = new List<UserRoleAssignment>();
        if (_store.UserRolesByUser.TryGetValue(userId, out var assignments))
        {
            foreach (var row in assignments.Values.OrderBy(r => r.AssignedAt))
            {
                if (!_store.Roles.TryGetValue(row.RoleId, out var role))
                {
                    continue;
                }

                result.Add(new UserRoleAssignment(row.UserId, row.RoleId, row.OrgId, role.Name, role.Scope, role.PermissionVersion, row.AssignedBy, row.AssignedAt));
            }
        }

        return Task.FromResult<IReadOnlyList<UserRoleAssignment>>(result);
    }

    public Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        var ids = new List<Guid>();
        if (_store.UserRolesByUser.TryGetValue(userId, out var assignments))
        {
            foreach (var key in assignments.Keys)
            {
                var expectedRoleScope = orgId is null ? "global" : "organization";
                if (InMemoryRbacStore.SameScope(key.OrgId, orgId)
                    && _store.Roles.TryGetValue(key.RoleId, out var role)
                    && role.Scope == expectedRoleScope)
                {
                    ids.Add(key.RoleId);
                }
            }
        }

        return Task.FromResult<IReadOnlyList<Guid>>(ids);
    }
}

public sealed class PostgresUserRoleService(
    IConfiguration configuration,
    Lazy<IPermissionCache>? cache = null,
    IAuditLogService? audit = null) : IUserRoleService
{
    public async Task AssignAsync(Guid userId, Guid roleId, Guid? orgId, Guid? assignedBy, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await RbacGuard.LockUserAsync(connection, transaction, userId, cancellationToken);
        await RbacGuard.LockRoleAsync(connection, transaction, roleId, cancellationToken);
        await EnsureRoleScopeAsync(connection, transaction, roleId, orgId, cancellationToken);
        if (orgId is { } organization)
        {
            await OrganizationOwnerGuard.LockOrganizationAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureOrganizationActiveAsync(connection, transaction, organization, cancellationToken);
            await RbacGuard.EnsureNotLeftMemberAsync(connection, transaction, organization, userId, cancellationToken);
        }
        if (await OrganizationOwnerGuard.IsOwnerRoleAsync(connection, transaction, roleId, cancellationToken))
            await OrganizationOwnerGuard.EnsureActiveUserAsync(connection, transaction, userId, cancellationToken);

        bool inserted;
        try
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO user_roles (id, user_id, role_id, org_id, assigned_by, assigned_at, row_version)
                VALUES (@id, @user, @role, @org, @assigned_by, now(), 1);
                """,
                connection, transaction);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("user", userId);
            cmd.Parameters.AddWithValue("role", roleId);
            cmd.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("assigned_by", (object?)assignedBy ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            inserted = true;
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            // Already assigned at this scope (global or org partial unique index) — idempotent no-op.
            inserted = false;
        }

        if (inserted && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(assignedBy, "role.assign", userId,
                    AuditLog.Metadata(("roleId", roleId), ("orgId", orgId))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(userId);
    }

    public async Task RemoveAsync(Guid userId, Guid roleId, Guid? orgId, CancellationToken cancellationToken = default, Guid? removedBy = null)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await RbacGuard.LockUserAsync(connection, transaction, userId, cancellationToken);
        await RbacGuard.LockRoleAsync(connection, transaction, roleId, cancellationToken);
        Guid? ownerOrganization = null;
        if (orgId is { } organization)
        {
            await OrganizationOwnerGuard.LockOrganizationAsync(connection, transaction, organization, cancellationToken);
            var canGrantOwnerPermission = await OrganizationOwnerGuard.RoleGrantsOwnerPermissionAsync(connection, transaction, roleId, cancellationToken);
            var isOwnerRole = await OrganizationOwnerGuard.IsOwnerRoleAsync(connection, transaction, roleId, cancellationToken);
            var wasActiveOwner = (isOwnerRole || canGrantOwnerPermission)
                && await OrganizationOwnerGuard.IsActiveOwnerAsync(connection, transaction, organization, userId, cancellationToken);
            if (wasActiveOwner) ownerOrganization = organization;
        }
        int deleted;
        await using (var del = new NpgsqlCommand(
            """
            DELETE FROM user_roles
            WHERE user_id = @user AND role_id = @role AND org_id IS NOT DISTINCT FROM @org;
            """,
            connection, transaction))
        {
            del.Parameters.AddWithValue("user", userId);
            del.Parameters.AddWithValue("role", roleId);
            del.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
            deleted = await del.ExecuteNonQueryAsync(cancellationToken);
        }

        if (deleted > 0 && ownerOrganization is { } scopedOrganization)
            await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, scopedOrganization, null, cancellationToken);

        if (deleted > 0 && audit is not null)
        {
            await audit.WriteInTransactionAsync(
                AuditLogEntry.ForUser(removedBy, "role.remove", userId,
                    AuditLog.Metadata(("roleId", roleId), ("orgId", orgId))),
                connection, transaction, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        cache?.Value.InvalidateUserAsync(userId);
    }

    public async Task<IReadOnlyList<UserRoleAssignment>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT ur.user_id, ur.role_id, ur.org_id, r.name, r.scope, r.permission_version, ur.assigned_by, ur.assigned_at
            FROM user_roles ur
            JOIN roles r ON r.id = ur.role_id
            WHERE ur.user_id = @user
            ORDER BY r.name;
            """,
            connection);
        cmd.Parameters.AddWithValue("user", userId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var result = new List<UserRoleAssignment>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(ReadAssignment(reader));
        }

        return result;
    }

    public async Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT ur.role_id
            FROM user_roles ur
            JOIN roles r ON r.id=ur.role_id AND r.scope=@scope
            WHERE ur.user_id = @user AND ur.org_id IS NOT DISTINCT FROM @org;
            """,
            connection);
        cmd.Parameters.AddWithValue("user", userId);
        cmd.Parameters.AddWithValue("org", (object?)orgId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("scope", orgId is null ? "global" : "organization");
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(reader.GetOrdinal("role_id")));
        }

        return ids;
    }

    private static UserRoleAssignment ReadAssignment(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("user_id")),
        reader.GetGuid(reader.GetOrdinal("role_id")),
        reader.IsDBNull(reader.GetOrdinal("org_id")) ? null : reader.GetGuid(reader.GetOrdinal("org_id")),
        reader.GetString(reader.GetOrdinal("name")),
        reader.GetString(reader.GetOrdinal("scope")),
        reader.GetInt32(reader.GetOrdinal("permission_version")),
        reader.IsDBNull(reader.GetOrdinal("assigned_by")) ? null : reader.GetGuid(reader.GetOrdinal("assigned_by")),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("assigned_at"))));

    private static async Task EnsureRoleScopeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, Guid? orgId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT scope FROM roles WHERE id=@id", connection, transaction);
        cmd.Parameters.AddWithValue("id", roleId);
        var scope = (string?)await cmd.ExecuteScalarAsync(cancellationToken);
        if (scope == (orgId is null ? "organization" : "global"))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role scope does not match assignment scope.");
    }
}
