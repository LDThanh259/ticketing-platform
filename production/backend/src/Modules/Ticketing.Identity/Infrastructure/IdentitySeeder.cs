using Npgsql;
using Microsoft.Extensions.Logging;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Seed roles/permissions mặc định (Phase 11). Idempotent: chạy lại nhiều lần
/// (kể cả nhiều pod cùng lúc) không tạo duplicate, không lỗi.
/// </summary>
public interface IIdentitySeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}

public sealed class PostgresIdentitySeeder(IConfiguration configuration, ILogger<PostgresIdentitySeeder>? logger = null) : IIdentitySeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var roleIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var preExistingRoles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in SeedCatalog.Roles)
        {
            await using (var existing = new NpgsqlCommand("SELECT scope,is_system FROM roles WHERE name=@name;", connection, transaction))
            {
                existing.Parameters.AddWithValue("name", role.Name);
                await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    preExistingRoles.Add(role.Name);
                    if (reader.GetString(0) != role.Scope || !reader.GetBoolean(1))
                        logger?.LogWarning("Seed role drift detected for {RoleName}: expected scope {ExpectedScope} and is_system=true, found scope {ActualScope} and is_system={ActualSystem}.",
                            role.Name, role.Scope, reader.GetString(0), reader.GetBoolean(1));
                }
            }
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO roles (id, name, description, scope, is_system, permission_version, created_at, updated_at)
                VALUES (@id, @name, @description, @scope, TRUE, 1, now(), now())
                ON CONFLICT (name) DO UPDATE SET
                    description = EXCLUDED.description,
                    scope = EXCLUDED.scope,
                    is_system = TRUE,
                    updated_at = now()
                RETURNING id;
                """,
                connection, transaction);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("name", role.Name);
            cmd.Parameters.AddWithValue("description", (object?)role.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("scope", role.Scope);
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            roleIds[role.Name] = scalar is Guid id
                ? id
                : throw new InvalidOperationException($"Seed role '{role.Name}' upsert failed.");
        }

        var permissionIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var permission in SeedCatalog.Permissions)
        {
            await using (var existing = new NpgsqlCommand("SELECT scope FROM permissions WHERE key=@key;", connection, transaction))
            {
                existing.Parameters.AddWithValue("key", permission.Key);
                var existingScope = (string?)await existing.ExecuteScalarAsync(cancellationToken);
                if (existingScope is not null && existingScope != permission.Scope)
                    logger?.LogWarning("Seed permission drift detected for {PermissionKey}: expected scope {ExpectedScope}, found {ActualScope}.", permission.Key, permission.Scope, existingScope);
            }
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO permissions (id, key, module, scope, description, created_at, updated_at)
                VALUES (@id, @key, @module, @scope, @description, now(), now())
                ON CONFLICT (key) DO UPDATE SET
                    module = EXCLUDED.module,
                    scope = EXCLUDED.scope,
                    description = EXCLUDED.description,
                    updated_at = now()
                RETURNING id;
                """,
                connection, transaction);
            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("key", permission.Key);
            cmd.Parameters.AddWithValue("module", permission.Module);
            cmd.Parameters.AddWithValue("scope", permission.Scope);
            cmd.Parameters.AddWithValue("description", (object?)permission.Description ?? DBNull.Value);
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            permissionIds[permission.Key] = scalar is Guid id
                ? id
                : throw new InvalidOperationException($"Seed permission '{permission.Key}' upsert failed.");
        }

        var rolesToBump = new HashSet<Guid>();
        foreach (var (roleName, keys) in SeedCatalog.RolePermissionKeys)
        {
            if (!roleIds.TryGetValue(roleName, out var roleId))
            {
                continue;
            }

            var actualLinks = new List<(Guid PermissionId, string Key)>();
            await using (var readLinks = new NpgsqlCommand(
                "SELECT rp.permission_id,p.key FROM role_permissions rp JOIN permissions p ON p.id=rp.permission_id WHERE rp.role_id=@role ORDER BY p.key;",
                connection, transaction))
            {
                readLinks.Parameters.AddWithValue("role", roleId);
                await using var reader = await readLinks.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) actualLinks.Add((reader.GetGuid(0), reader.GetString(1)));
            }
            var expectedKeys = keys.ToHashSet(StringComparer.Ordinal);
            var actualKeys = actualLinks.Select(link => link.Key).ToHashSet(StringComparer.Ordinal);
            var missingKeys = expectedKeys.Except(actualKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var extraKeys = actualKeys.Except(expectedKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (preExistingRoles.Contains(roleName) && (missingKeys.Length > 0 || extraKeys.Length > 0))
                logger?.LogWarning("Seed role permission drift detected for {RoleName}: missing [{MissingKeys}], extra [{ExtraKeys}].", roleName, string.Join(", ", missingKeys), string.Join(", ", extraKeys));

            foreach (var link in actualLinks.Where(link => !expectedKeys.Contains(link.Key)))
            {
                await using var unlink = new NpgsqlCommand(
                    "DELETE FROM role_permissions WHERE role_id=@role AND permission_id=@permission;", connection, transaction);
                unlink.Parameters.AddWithValue("role", roleId);
                unlink.Parameters.AddWithValue("permission", link.PermissionId);
                if (await unlink.ExecuteNonQueryAsync(cancellationToken) > 0) rolesToBump.Add(roleId);
            }

            foreach (var key in keys)
            {
                if (!permissionIds.TryGetValue(key, out var permissionId) || actualKeys.Contains(key))
                {
                    continue;
                }

                await using var link = new NpgsqlCommand(
                    "INSERT INTO role_permissions (role_id, permission_id, created_at) VALUES (@role, @perm, now()) ON CONFLICT DO NOTHING;",
                    connection, transaction);
                link.Parameters.AddWithValue("role", roleId);
                link.Parameters.AddWithValue("perm", permissionId);
                if (await link.ExecuteNonQueryAsync(cancellationToken) > 0)
                    rolesToBump.Add(roleId);
            }
        }

        foreach (var roleId in rolesToBump)
        {
            await using var bump = new NpgsqlCommand(
                "UPDATE roles SET permission_version = permission_version + 1, updated_at = now() WHERE id = @id;",
                connection, transaction);
            bump.Parameters.AddWithValue("id", roleId);
            await bump.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}

public sealed class InMemoryIdentitySeeder(
    InMemoryRbacStore store,
    IRoleService roles,
    IPermissionService permissions,
    ILogger<InMemoryIdentitySeeder>? logger = null) : IIdentitySeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var preExistingRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in SeedCatalog.Roles)
        {
            var existing = store.Roles.Values.FirstOrDefault(r => string.Equals(r.Name, role.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) preExistingRoles.Add(role.Name);
            if (existing is null)
            {
                var created = await roles.CreateAsync(new CreateRoleRequest(role.Name, role.Description, role.Scope), cancellationToken);
                existing = store.Roles[created.Id];
            }
            if (preExistingRoles.Contains(role.Name) && (existing.Scope != role.Scope || !existing.IsSystem))
                logger?.LogWarning("Seed role drift detected for {RoleName}: expected scope {ExpectedScope} and is_system=true, found scope {ActualScope} and is_system={ActualSystem}.",
                    role.Name, role.Scope, existing.Scope, existing.IsSystem);
            store.Roles[existing.Id] = existing with { Description = role.Description, Scope = role.Scope, IsSystem = true };
        }

        foreach (var permission in SeedCatalog.Permissions)
        {
            var existing = store.Permissions.Values.FirstOrDefault(p => string.Equals(p.Key, permission.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                var created = await permissions.CreateAsync(new CreatePermissionRequest(permission.Key, permission.Module, permission.Scope, permission.Description), cancellationToken);
                existing = store.Permissions[created.Id];
            }
            if (existing.Scope != permission.Scope)
                logger?.LogWarning("Seed permission drift detected for {PermissionKey}: expected scope {ExpectedScope}, found {ActualScope}.", permission.Key, permission.Scope, existing.Scope);
            store.Permissions[existing.Id] = existing with { Module = permission.Module, Scope = permission.Scope, Description = permission.Description };
        }

        foreach (var (roleName, keys) in SeedCatalog.RolePermissionKeys)
        {
            var role = store.Roles.Values.FirstOrDefault(r => string.Equals(r.Name, roleName, StringComparison.OrdinalIgnoreCase));
            if (role is null)
            {
                continue;
            }

            var expected = new SortedSet<Guid>(keys
                .Select(key => store.Permissions.Values.FirstOrDefault(permission => string.Equals(permission.Key, key, StringComparison.Ordinal))?.Id)
                .Where(id => id is not null)
                .Select(id => id!.Value));
            var actual = store.RolePermissions.GetOrAdd(role.Id, _ => new SortedSet<Guid>());
            var expectedKeys = keys.ToHashSet(StringComparer.Ordinal);
            var actualKeys = actual.Where(id => store.Permissions.TryGetValue(id, out var permission)).Select(id => store.Permissions[id].Key).ToHashSet(StringComparer.Ordinal);
            var missing = expectedKeys.Except(actualKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var extra = actualKeys.Except(expectedKeys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (preExistingRoles.Contains(roleName) && (missing.Length > 0 || extra.Length > 0))
                logger?.LogWarning("Seed role permission drift detected for {RoleName}: missing [{MissingKeys}], extra [{ExtraKeys}].", roleName, string.Join(", ", missing), string.Join(", ", extra));

            if (!actual.SetEquals(expected))
            {
                actual.Clear();
                actual.UnionWith(expected);
                store.Roles[role.Id] = role with { PermissionVersion = role.PermissionVersion + 1, UpdatedAt = DateTime.UtcNow };
            }
        }
    }
}
