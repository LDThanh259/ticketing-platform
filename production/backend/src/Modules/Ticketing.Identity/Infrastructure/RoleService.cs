using Npgsql;

namespace Ticketing.Identity.Infrastructure;

public interface IRoleService
{
    Task<RoleDto?> GetAsync(Guid roleId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RoleDto>> ListAsync(string? scope = null, CancellationToken cancellationToken = default);
    Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken = default);
    Task<RoleDto> UpdateAsync(Guid roleId, UpdateRoleRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid roleId, CancellationToken cancellationToken = default);
    Task AddPermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default);
    Task RemovePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default);
    Task<RolePermissionSnapshot> GetPermissionSnapshotAsync(Guid roleId, CancellationToken cancellationToken = default);
}

public sealed class InMemoryRoleService : IRoleService
{
    private readonly InMemoryRbacStore _store;
    private readonly InMemoryUserStore? _users;

    public InMemoryRoleService(InMemoryRbacStore store, InMemoryUserStore? users = null)
    {
        _store = store;
        _users = users;
    }

    public Task<RoleDto?> GetAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        var row = _store.Roles.TryGetValue(roleId, out var r) ? r : null;
        return Task.FromResult(row is null ? null : ToDto(row));
    }

    public Task<IReadOnlyList<RoleDto>> ListAsync(string? scope = null, CancellationToken cancellationToken = default)
    {
        var roles = _store.Roles.Values
            .Where(r => scope is null || string.Equals(r.Scope, scope, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToDto)
            .ToList();
        return Task.FromResult<IReadOnlyList<RoleDto>>(roles);
    }

    public Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role name is required.");
        }

        if (request.Scope is not ("global" or "organization"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role scope must be 'global' or 'organization'.");
        }

        if (request.IsSystem)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "System roles are managed by the seed catalog.");

        if (_store.Roles.Values.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A role with this name already exists.");
        }

        var now = DateTime.UtcNow;
        var row = new InMemoryRbacStore.RoleRow(Guid.NewGuid(), name, request.Description, request.Scope, false, 1, 1, now, now);
        _store.Roles[row.Id] = row;
        return Task.FromResult(ToDto(row));
    }

    public Task<RoleDto> UpdateAsync(Guid roleId, UpdateRoleRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role name is required.");
        }

        if (!_store.Roles.TryGetValue(roleId, out var row))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        if (row.IsSystem)
            throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");

        if (row.Name == "org_owner" && row.Scope == "organization" && name != row.Name)
        {
            throw new DomainException(BusinessErrorCodes.ValidationError, "The org_owner role name cannot be changed.");
        }

        if (row.RowVersion != request.ExpectedRowVersion)
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Role was modified by another request.");
        }

        if (_store.Roles.Values.Any(r => r.Id != roleId && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A role with this name already exists.");
        }

        var updated = row with { Name = name, Description = request.Description, RowVersion = row.RowVersion + 1, UpdatedAt = DateTime.UtcNow };
        _store.Roles[roleId] = updated;
        return Task.FromResult(ToDto(updated));
    }

    public Task DeleteAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        if (!_store.Roles.TryGetValue(roleId, out var row))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        if (row.IsSystem)
        {
            throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");
        }

        if (_store.UserRolesByUser.Values.Any(assignments => assignments.Keys.Any(k => k.RoleId == roleId)))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Role is assigned to one or more users.");
        }

        _store.Roles.TryRemove(roleId, out _);
        _store.RolePermissions.TryRemove(roleId, out _);
        return Task.CompletedTask;
    }

    public Task AddPermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default)
    {
        if (!_store.Roles.TryGetValue(roleId, out var role))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        if (role.IsSystem)
            throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");

        if (!_store.Permissions.ContainsKey(permissionId))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        }

        lock (_store)
        {
            var set = _store.RolePermissions.GetOrAdd(roleId, _ => new SortedSet<Guid>());
            if (set.Add(permissionId) && _store.Roles.TryGetValue(roleId, out var row))
                _store.Roles[roleId] = row with { PermissionVersion = row.PermissionVersion + 1, UpdatedAt = DateTime.UtcNow };
        }

        return Task.CompletedTask;
    }

    public Task RemovePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default)
    {
        if (!_store.Roles.TryGetValue(roleId, out var role))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        if (role.IsSystem)
            throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");

        lock (_store)
        {
            var permissionKey = _store.Permissions.TryGetValue(permissionId, out var permission) ? permission.Key : null;
            var organizationsWithActiveOwner = permissionKey == OrganizationOwnerGuard.OwnerPermission
                ? _store.Organizations.Keys.Where(orgId => OrganizationOwnerGuard.HasActiveOwner(_store, orgId, users: _users)).ToArray()
                : [];
            var removed = _store.RolePermissions.TryGetValue(roleId, out var set) && set.Remove(permissionId);
            if (removed && permissionKey == OrganizationOwnerGuard.OwnerPermission
                && organizationsWithActiveOwner.Any(orgId => !OrganizationOwnerGuard.HasActiveOwner(_store, orgId, users: _users)))
            {
                set!.Add(permissionId);
                throw new ConflictException(BusinessErrorCodes.OrganizationOwnerInvariantViolation, "The role change would leave an active organization without a valid owner.");
            }
            if (removed && _store.Roles.TryGetValue(roleId, out var row))
                _store.Roles[roleId] = row with { PermissionVersion = row.PermissionVersion + 1, UpdatedAt = DateTime.UtcNow };
        }

        return Task.CompletedTask;
    }

    public Task<RolePermissionSnapshot> GetPermissionSnapshotAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        if (!_store.Roles.TryGetValue(roleId, out var row))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        var keys = _store.RolePermissions.TryGetValue(roleId, out var set)
            ? set.Where(id => _store.Permissions.ContainsKey(id)).Select(id => _store.Permissions[id].Key)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : new List<string>();

        return Task.FromResult(new RolePermissionSnapshot(roleId, row.PermissionVersion, keys));
    }

    private static RoleDto ToDto(InMemoryRbacStore.RoleRow row) => new(
        row.Id, row.Name, row.Description, row.Scope, row.IsSystem, row.PermissionVersion, row.RowVersion, row.CreatedAt, row.UpdatedAt);
}

public sealed class PostgresRoleService(IConfiguration configuration) : IRoleService
{
    private const string SelectColumns =
        "id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at";

    public async Task<RoleDto?> GetAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            $"SELECT {SelectColumns} FROM roles WHERE id = @id LIMIT 1;",
            connection);
        cmd.Parameters.AddWithValue("id", roleId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadRole(reader) : null;
    }

    public async Task<IReadOnlyList<RoleDto>> ListAsync(string? scope = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            scope is null
                ? $"SELECT {SelectColumns} FROM roles ORDER BY name;"
                : $"SELECT {SelectColumns} FROM roles WHERE scope = @scope ORDER BY name;",
            connection);
        if (scope is not null)
        {
            cmd.Parameters.AddWithValue("scope", scope);
        }

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var roles = new List<RoleDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            roles.Add(ReadRole(reader));
        }

        return roles;
    }

    public async Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role name is required.");
        }

        if (request.Scope is not ("global" or "organization"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role scope must be 'global' or 'organization'.");
        }

        if (request.IsSystem)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "System roles are managed by the seed catalog.");

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            $"""
            INSERT INTO roles (id, name, description, scope, is_system, permission_version, row_version, created_at, updated_at)
            VALUES (@id, @name, @description, @scope, FALSE, 1, 1, now(), now())
            ON CONFLICT (name) DO NOTHING
            RETURNING {SelectColumns};
            """,
            connection);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("name", name);
        cmd.Parameters.AddWithValue("description", (object?)request.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("scope", request.Scope);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A role with this name already exists.");
        }

        return ReadRole(reader);
    }

    public async Task<RoleDto> UpdateAsync(Guid roleId, UpdateRoleRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Role name is required.");
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using (var ownerRole = new NpgsqlCommand(
            "SELECT name, scope, is_system FROM roles WHERE id = @id LIMIT 1;", connection))
        {
            ownerRole.Parameters.AddWithValue("id", roleId);
            await using var reader = await ownerRole.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
            }

            if (reader.GetBoolean(reader.GetOrdinal("is_system")))
                throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");

            if (reader.GetString(reader.GetOrdinal("name")) == "org_owner"
                && reader.GetString(reader.GetOrdinal("scope")) == "organization"
                && name != "org_owner")
            {
                throw new DomainException(BusinessErrorCodes.ValidationError, "The org_owner role name cannot be changed.");
            }
        }

        try
        {
            await using var cmd = new NpgsqlCommand(
                $"""
                UPDATE roles
                SET name = @name,
                    description = @description,
                    row_version = row_version + 1,
                    updated_at = now()
                WHERE id = @id AND row_version = @expected
                RETURNING {SelectColumns};
                """,
                connection);
            cmd.Parameters.AddWithValue("id", roleId);
            cmd.Parameters.AddWithValue("name", name);
            cmd.Parameters.AddWithValue("description", (object?)request.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("expected", request.ExpectedRowVersion);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadRole(reader);
            }
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A role with this name already exists.");
        }

        if (!await ExistsAsync(connection, roleId, cancellationToken))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }

        throw new ConflictException(BusinessErrorCodes.Conflict, "Role was modified by another request.");
    }

    public async Task DeleteAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var check = new NpgsqlCommand("SELECT is_system FROM roles WHERE id = @id FOR UPDATE;", connection, transaction))
        {
            check.Parameters.AddWithValue("id", roleId);
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
            }

            if (reader.GetBoolean(reader.GetOrdinal("is_system")))
                throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");
        }

        await using (var assigned = new NpgsqlCommand("SELECT 1 FROM user_roles WHERE role_id = @id LIMIT 1;", connection, transaction))
        {
            assigned.Parameters.AddWithValue("id", roleId);
            await using var reader = await assigned.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                throw new ConflictException(BusinessErrorCodes.Conflict, "Role is assigned to one or more users.");
            }
        }

        await using (var del = new NpgsqlCommand("DELETE FROM roles WHERE id = @id;", connection, transaction))
        {
            del.Parameters.AddWithValue("id", roleId);
            await del.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AddPermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await EnsureMutableRoleAsync(connection, transaction, roleId, cancellationToken);
        await RbacGuard.EnsurePermissionExistsAsync(connection, transaction, permissionId, cancellationToken);

        var inserted = false;
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO role_permissions (role_id, permission_id, created_at)
            VALUES (@role, @perm, now())
            ON CONFLICT (role_id, permission_id) DO NOTHING
            RETURNING role_id;
            """,
            connection, transaction))
        {
            insert.Parameters.AddWithValue("role", roleId);
            insert.Parameters.AddWithValue("perm", permissionId);
            await using var reader = await insert.ExecuteReaderAsync(cancellationToken);
            inserted = await reader.ReadAsync(cancellationToken);
        }

        if (inserted)
        {
            await BumpPermissionVersionAsync(connection, transaction, roleId, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RemovePermissionAsync(Guid roleId, Guid permissionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await EnsureMutableRoleAsync(connection, transaction, roleId, cancellationToken);
        await RbacGuard.EnsurePermissionExistsAsync(connection, transaction, permissionId, cancellationToken);
        var affectedOrganizations = new List<Guid>();
        await using (var organizations = new NpgsqlCommand(
            "SELECT DISTINCT m.org_id FROM user_roles ur JOIN organization_members m ON m.org_id=ur.org_id AND m.user_id=ur.user_id WHERE ur.role_id=@role AND ur.org_id IS NOT NULL AND m.status='active' ORDER BY m.org_id;",
            connection, transaction))
        {
            organizations.Parameters.AddWithValue("role", roleId);
            await using var reader = await organizations.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) affectedOrganizations.Add(reader.GetGuid(0));
        }
        foreach (var orgId in affectedOrganizations)
            await OrganizationOwnerGuard.LockOrganizationAsync(connection, transaction, orgId, cancellationToken);

        var permissionKey = (string?)null;
        await using (var permission = new NpgsqlCommand("SELECT key FROM permissions WHERE id=@id;", connection, transaction))
        {
            permission.Parameters.AddWithValue("id", permissionId);
            permissionKey = (string?)await permission.ExecuteScalarAsync(cancellationToken);
        }
        var organizationsWithActiveOwner = new List<Guid>();
        if (permissionKey == OrganizationOwnerGuard.OwnerPermission)
            foreach (var orgId in affectedOrganizations)
                if (await OrganizationOwnerGuard.HasActiveOwnerAsync(connection, transaction, orgId, null, cancellationToken))
                    organizationsWithActiveOwner.Add(orgId);

        int deleted;
        await using (var del = new NpgsqlCommand(
            "DELETE FROM role_permissions WHERE role_id = @role AND permission_id = @perm;",
            connection, transaction))
        {
            del.Parameters.AddWithValue("role", roleId);
            del.Parameters.AddWithValue("perm", permissionId);
            deleted = await del.ExecuteNonQueryAsync(cancellationToken);
        }

        if (deleted > 0 && permissionKey == OrganizationOwnerGuard.OwnerPermission)
            foreach (var orgId in organizationsWithActiveOwner)
                await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, orgId, null, cancellationToken);

        if (deleted > 0)
        {
            await BumpPermissionVersionAsync(connection, transaction, roleId, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<RolePermissionSnapshot> GetPermissionSnapshotAsync(Guid roleId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        int version;
        await using (var versionCmd = new NpgsqlCommand("SELECT permission_version FROM roles WHERE id = @id LIMIT 1;", connection))
        {
            versionCmd.Parameters.AddWithValue("id", roleId);
            await using var reader = await versionCmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
            }

            version = reader.GetInt32(reader.GetOrdinal("permission_version"));
        }

        var keys = new List<string>();
        await using (var keysCmd = new NpgsqlCommand(
            """
            SELECT p.key
            FROM role_permissions rp
            JOIN permissions p ON p.id = rp.permission_id
            WHERE rp.role_id = @id
            ORDER BY p.key;
            """,
            connection))
        {
            keysCmd.Parameters.AddWithValue("id", roleId);
            await using var reader = await keysCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                keys.Add(reader.GetString(reader.GetOrdinal("key")));
            }
        }

        return new RolePermissionSnapshot(roleId, version, keys);
    }

    private static async Task<bool> ExistsAsync(NpgsqlConnection connection, Guid roleId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM roles WHERE id = @id LIMIT 1;", connection);
        cmd.Parameters.AddWithValue("id", roleId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken);
    }

    private static async Task EnsureMutableRoleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT is_system FROM roles WHERE id=@id FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("id", roleId);
        var isSystem = await cmd.ExecuteScalarAsync(ct);
        if (isSystem is null) throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        if ((bool)isSystem) throw new ConflictException(BusinessErrorCodes.SystemRoleReadOnly, "System roles are managed by the seed catalog.");
    }

    private static async Task BumpPermissionVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, CancellationToken cancellationToken)
    {
        await using var bump = new NpgsqlCommand(
            "UPDATE roles SET permission_version = permission_version + 1, updated_at = now() WHERE id = @id;",
            connection, transaction);
        bump.Parameters.AddWithValue("id", roleId);
        await bump.ExecuteNonQueryAsync(cancellationToken);
    }

    private static RoleDto ReadRole(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("id")),
        reader.GetString(reader.GetOrdinal("name")),
        reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString(reader.GetOrdinal("description")),
        reader.GetString(reader.GetOrdinal("scope")),
        reader.GetBoolean(reader.GetOrdinal("is_system")),
        reader.GetInt32(reader.GetOrdinal("permission_version")),
        reader.GetInt32(reader.GetOrdinal("row_version")),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("created_at"))),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("updated_at"))));
}
