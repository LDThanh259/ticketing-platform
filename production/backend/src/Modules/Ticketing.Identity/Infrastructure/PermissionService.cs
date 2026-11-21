using Npgsql;

namespace Ticketing.Identity.Infrastructure;

public interface IPermissionService
{
    Task<IReadOnlyList<PermissionDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<PermissionDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<PermissionDto> CreateAsync(CreatePermissionRequest request, CancellationToken cancellationToken = default);
    Task<PermissionDto> UpdateAsync(Guid id, UpdatePermissionRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed class InMemoryPermissionService : IPermissionService
{
    private readonly InMemoryRbacStore _store;
    private readonly Lazy<IPermissionCache>? _cache;

    public InMemoryPermissionService(InMemoryRbacStore store, Lazy<IPermissionCache>? cache = null)
    {
        _store = store;
        _cache = cache;
    }

    public Task<IReadOnlyList<PermissionDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var list = _store.Permissions.Values
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(ToDto)
            .ToList();
        return Task.FromResult<IReadOnlyList<PermissionDto>>(list);
    }

    public Task<PermissionDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        var row = _store.Permissions.Values.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal));
        return Task.FromResult(row is null ? null : ToDto(row));
    }

    public Task<PermissionDto> CreateAsync(CreatePermissionRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim();
        var module = request.Module?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission key is required.");
        }

        if (string.IsNullOrWhiteSpace(module))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission module is required.");
        }

        if (request.Scope is not ("global" or "organization" or "both"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope must be 'global', 'organization' or 'both'.");
        }

        if (_store.Permissions.Values.Any(p => string.Equals(p.Key, key, StringComparison.Ordinal)))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A permission with this key already exists.");
        }

        var now = DateTime.UtcNow;
        var row = new InMemoryRbacStore.PermissionRow(Guid.NewGuid(), key, module, request.Scope, request.Description, now, now);
        _store.Permissions[row.Id] = row;
        return Task.FromResult(ToDto(row));
    }

    public Task<PermissionDto> UpdateAsync(Guid id, UpdatePermissionRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim();
        var module = request.Module?.Trim();
        if (string.IsNullOrWhiteSpace(key))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission key is required.");
        if (string.IsNullOrWhiteSpace(module))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission module is required.");
        if (request.Scope is not ("global" or "organization" or "both"))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope must be 'global', 'organization' or 'both'.");

        InMemoryRbacStore.PermissionRow updated;
        string previousKey;
        Guid[] affectedUsers;
        lock (_store)
        {
            if (!_store.Permissions.TryGetValue(id, out var current))
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
            EnsureCustomPermission(current.Key);
            if (current.Scope != request.Scope && IsAssigned(id))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Scope cannot change while this permission is assigned. Create a new permission with the required scope.");
            if (_store.Permissions.Values.Any(p => p.Id != id && string.Equals(p.Key, key, StringComparison.Ordinal)))
                throw new ConflictException(BusinessErrorCodes.Conflict, "A permission with this key already exists.");

            previousKey = current.Key;
            updated = current with { Key = key, Module = module, Scope = request.Scope, Description = request.Description?.Trim(), UpdatedAt = DateTime.UtcNow };
            _store.Permissions[id] = updated;
            var roleIds = _store.RolePermissions.Where(link => link.Value.Contains(id)).Select(link => link.Key).ToHashSet();
            foreach (var roleId in roleIds)
            {
                if (_store.Roles.TryGetValue(roleId, out var role))
                    _store.Roles[roleId] = role with { PermissionVersion = role.PermissionVersion + 1, UpdatedAt = updated.UpdatedAt };
            }
            affectedUsers = _store.UserPermissionsByUser
                .Where(entry => entry.Value.Keys.Any(key => key.PermissionId == id))
                .Select(entry => entry.Key)
                .Concat(_store.UserRolesByUser
                    .Where(entry => entry.Value.Keys.Any(key => roleIds.Contains(key.RoleId)))
                    .Select(entry => entry.Key))
                .Distinct()
                .ToArray();
        }
        InvalidateUsers(affectedUsers);
        return Task.FromResult(ToDto(updated));

        bool IsAssigned(Guid permissionId) =>
            _store.RolePermissions.Values.Any(ids => ids.Contains(permissionId)) ||
            _store.UserPermissionsByUser.Values.Any(assignments => assignments.Keys.Any(key => key.PermissionId == permissionId));
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (_store)
        {
            if (!_store.Permissions.TryGetValue(id, out var current))
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
            EnsureCustomPermission(current.Key);
            if (_store.RolePermissions.Values.Any(ids => ids.Contains(id)) ||
                _store.UserPermissionsByUser.Values.Any(assignments => assignments.Keys.Any(item => item.PermissionId == id)))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Permission is assigned to a role or user. Remove its assignments before deleting it.");
            _store.Permissions.TryRemove(id, out _);
        }
        return Task.CompletedTask;
    }

    private static void EnsureCustomPermission(string key)
    {
        if (SeedCatalog.Permissions.Any(permission => permission.Key == key))
            throw new ConflictException(BusinessErrorCodes.Conflict, "Built-in permissions are managed by the permission catalog and cannot be changed or deleted.");
    }

    private void InvalidateUsers(IEnumerable<Guid> userIds)
    {
        if (_cache is null) return;
        foreach (var userId in userIds) _cache.Value.InvalidateUserAsync(userId);
    }

    private static PermissionDto ToDto(InMemoryRbacStore.PermissionRow row) => new(
        row.Id, row.Key, row.Module, row.Scope, row.Description, row.CreatedAt, row.UpdatedAt,
        SeedCatalog.Permissions.Any(permission => permission.Key == row.Key));
}

public sealed class PostgresPermissionService(IConfiguration configuration, Lazy<IPermissionCache>? cache = null) : IPermissionService
{
    private readonly Lazy<IPermissionCache>? _cache = cache;
    public async Task<IReadOnlyList<PermissionDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, key, module, scope, description, created_at, updated_at
            FROM permissions
            ORDER BY key;
            """,
            connection);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var list = new List<PermissionDto>();
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadPermission(reader));
        }

        return list;
    }

    public async Task<PermissionDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, key, module, scope, description, created_at, updated_at
            FROM permissions
            WHERE key = @key
            LIMIT 1;
            """,
            connection);
        cmd.Parameters.AddWithValue("key", key);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadPermission(reader) : null;
    }

    public async Task<PermissionDto> CreateAsync(CreatePermissionRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim();
        var module = request.Module?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission key is required.");
        }

        if (string.IsNullOrWhiteSpace(module))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission module is required.");
        }

        if (request.Scope is not ("global" or "organization" or "both"))
        {
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope must be 'global', 'organization' or 'both'.");
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO permissions (id, key, module, scope, description, created_at, updated_at)
            VALUES (@id, @key, @module, @scope, @description, now(), now())
            ON CONFLICT (key) DO NOTHING
            RETURNING id, key, module, scope, description, created_at, updated_at;
            """,
            connection);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("module", module);
        cmd.Parameters.AddWithValue("scope", request.Scope);
        cmd.Parameters.AddWithValue("description", (object?)request.Description ?? DBNull.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "A permission with this key already exists.");
        }

        return ReadPermission(reader);
    }

    public async Task<PermissionDto> UpdateAsync(Guid id, UpdatePermissionRequest request, CancellationToken cancellationToken = default)
    {
        var key = request.Key?.Trim();
        var module = request.Module?.Trim();
        if (string.IsNullOrWhiteSpace(key))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission key is required.");
        if (string.IsNullOrWhiteSpace(module))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission module is required.");
        if (request.Scope is not ("global" or "organization" or "both"))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope must be 'global', 'organization' or 'both'.");

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        string previousKey;
        string previousScope;
        await using (var existing = new NpgsqlCommand("SELECT key, scope FROM permissions WHERE id=@id FOR UPDATE;", connection, transaction))
        {
            existing.Parameters.AddWithValue("id", id);
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
            previousKey = reader.GetString(0);
            previousScope = reader.GetString(1);
        }
        EnsureCustomPermission(previousKey);
        if (previousScope != request.Scope)
        {
            await using var assigned = new NpgsqlCommand("""
                SELECT EXISTS (SELECT 1 FROM role_permissions WHERE permission_id=@id)
                    OR EXISTS (SELECT 1 FROM user_permissions WHERE permission_id=@id);
                """, connection, transaction);
            assigned.Parameters.AddWithValue("id", id);
            if ((bool)(await assigned.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Scope cannot change while this permission is assigned. Create a new permission with the required scope.");
        }

        var affectedUsers = new List<Guid>();
        await using (var affected = new NpgsqlCommand("""
            SELECT user_id FROM user_permissions WHERE permission_id=@id
            UNION
            SELECT ur.user_id FROM user_roles ur
            JOIN role_permissions rp ON rp.role_id=ur.role_id
            WHERE rp.permission_id=@id;
            """, connection, transaction))
        {
            affected.Parameters.AddWithValue("id", id);
            await using var reader = await affected.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) affectedUsers.Add(reader.GetGuid(0));
        }

        await using var update = new NpgsqlCommand("""
            UPDATE permissions SET key=@key, module=@module, scope=@scope, description=@description, updated_at=now()
            WHERE id=@id AND NOT EXISTS (
                SELECT 1 FROM permissions other WHERE other.key=@key AND other.id<>@id)
            RETURNING id, key, module, scope, description, created_at, updated_at;
            """, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("key", key);
        update.Parameters.AddWithValue("module", module);
        update.Parameters.AddWithValue("scope", request.Scope);
        update.Parameters.AddWithValue("description", (object?)request.Description?.Trim() ?? DBNull.Value);
        PermissionDto result;
        await using (var reader = await update.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new ConflictException(BusinessErrorCodes.Conflict, "A permission with this key already exists.");
            result = ReadPermission(reader);
        }
        if (previousKey != result.Key)
        {
            await using var bump = new NpgsqlCommand("""
                UPDATE roles SET permission_version=permission_version+1, updated_at=now()
                WHERE id IN (SELECT role_id FROM role_permissions WHERE permission_id=@id);
                """, connection, transaction);
            bump.Parameters.AddWithValue("id", id);
            await bump.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        foreach (var userId in affectedUsers) _cache?.Value.InvalidateUserAsync(userId);
        if (previousKey != result.Key) _cache?.Value.InvalidatePermissionAsync(previousKey);
        return result;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        string key;
        await using (var existing = new NpgsqlCommand("SELECT key FROM permissions WHERE id=@id FOR UPDATE;", connection, transaction))
        {
            existing.Parameters.AddWithValue("id", id);
            key = await existing.ExecuteScalarAsync(cancellationToken) as string
                ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        }
        EnsureCustomPermission(key);
        await using (var assigned = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM role_permissions WHERE permission_id=@id)
                OR EXISTS (SELECT 1 FROM user_permissions WHERE permission_id=@id);
            """, connection, transaction))
        {
            assigned.Parameters.AddWithValue("id", id);
            if ((bool)(await assigned.ExecuteScalarAsync(cancellationToken) ?? false))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Permission is assigned to a role or user. Remove its assignments before deleting it.");
        }
        await using var delete = new NpgsqlCommand("DELETE FROM permissions WHERE id=@id;", connection, transaction);
        delete.Parameters.AddWithValue("id", id);
        if (await delete.ExecuteNonQueryAsync(cancellationToken) == 0)
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        await transaction.CommitAsync(cancellationToken);
        _cache?.Value.InvalidatePermissionAsync(key);
    }

    private static void EnsureCustomPermission(string key)
    {
        if (SeedCatalog.Permissions.Any(permission => permission.Key == key))
            throw new ConflictException(BusinessErrorCodes.Conflict, "Built-in permissions are managed by the permission catalog and cannot be changed or deleted.");
    }

    private static PermissionDto ReadPermission(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("id")),
        reader.GetString(reader.GetOrdinal("key")),
        reader.GetString(reader.GetOrdinal("module")),
        reader.GetString(reader.GetOrdinal("scope")),
        reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString(reader.GetOrdinal("description")),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("created_at"))),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("updated_at"))),
        SeedCatalog.Permissions.Any(permission =>
            permission.Key == reader.GetString(reader.GetOrdinal("key"))));
}
