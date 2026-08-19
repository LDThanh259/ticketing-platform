using Npgsql;

namespace Ticketing.Identity.Infrastructure;

public interface IPermissionService
{
    Task<IReadOnlyList<PermissionDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<PermissionDto?> GetByKeyAsync(string key, CancellationToken cancellationToken = default);
    Task<PermissionDto> CreateAsync(CreatePermissionRequest request, CancellationToken cancellationToken = default);
}

public sealed class InMemoryPermissionService : IPermissionService
{
    private readonly InMemoryRbacStore _store;

    public InMemoryPermissionService(InMemoryRbacStore store) => _store = store;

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

    private static PermissionDto ToDto(InMemoryRbacStore.PermissionRow row) => new(
        row.Id, row.Key, row.Module, row.Scope, row.Description, row.CreatedAt, row.UpdatedAt);
}

public sealed class PostgresPermissionService(IConfiguration configuration) : IPermissionService
{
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

    private static PermissionDto ReadPermission(NpgsqlDataReader reader) => new(
        reader.GetGuid(reader.GetOrdinal("id")),
        reader.GetString(reader.GetOrdinal("key")),
        reader.GetString(reader.GetOrdinal("module")),
        reader.GetString(reader.GetOrdinal("scope")),
        reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString(reader.GetOrdinal("description")),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("created_at"))),
        RbacGuard.Utc(reader.GetDateTime(reader.GetOrdinal("updated_at"))));
}