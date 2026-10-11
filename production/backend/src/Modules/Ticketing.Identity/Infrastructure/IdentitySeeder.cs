using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Seed roles/permissions mặc định (Phase 11). Idempotent: chạy lại nhiều lần
/// (kể cả nhiều pod cùng lúc) không tạo duplicate, không lỗi.
/// </summary>
public interface IIdentitySeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}

public sealed class PostgresIdentitySeeder(IConfiguration configuration) : IIdentitySeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var roleIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var role in SeedCatalog.Roles)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO roles (id, name, description, scope, is_system, permission_version, created_at, updated_at)
                VALUES (@id, @name, @description, @scope, TRUE, 1, now(), now())
                ON CONFLICT (name) DO UPDATE SET
                    description = EXCLUDED.description,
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

            foreach (var key in keys)
            {
                if (!permissionIds.TryGetValue(key, out var permissionId))
                {
                    continue;
                }

                await using var link = new NpgsqlCommand(
                    "INSERT INTO role_permissions (role_id, permission_id, created_at) VALUES (@role, @perm, now()) ON CONFLICT DO NOTHING;",
                    connection, transaction);
                link.Parameters.AddWithValue("role", roleId);
                link.Parameters.AddWithValue("perm", permissionId);
                if (await link.ExecuteNonQueryAsync(cancellationToken) > 0)
                {
                    rolesToBump.Add(roleId);
                }
            }

            foreach (var permission in permissionIds
                .Where(permission => !keys.Contains(permission.Key, StringComparer.Ordinal)))
            {
                await using var unlink = new NpgsqlCommand(
                    "DELETE FROM role_permissions WHERE role_id = @role AND permission_id = @perm;",
                    connection, transaction);
                unlink.Parameters.AddWithValue("role", roleId);
                unlink.Parameters.AddWithValue("perm", permission.Value);
                if (await unlink.ExecuteNonQueryAsync(cancellationToken) > 0)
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
    IPermissionService permissions) : IIdentitySeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var role in SeedCatalog.Roles)
        {
            if (!store.Roles.Values.Any(r => string.Equals(r.Name, role.Name, StringComparison.OrdinalIgnoreCase)))
                await roles.CreateAsync(new CreateRoleRequest(role.Name, role.Description, role.Scope, IsSystem: true), cancellationToken);
        }

        foreach (var permission in SeedCatalog.Permissions)
        {
            if (!store.Permissions.Values.Any(p => string.Equals(p.Key, permission.Key, StringComparison.OrdinalIgnoreCase)))
                await permissions.CreateAsync(new CreatePermissionRequest(permission.Key, permission.Module, permission.Scope, permission.Description), cancellationToken);
        }

        foreach (var (roleName, keys) in SeedCatalog.RolePermissionKeys)
        {
            var role = store.Roles.Values.FirstOrDefault(r => string.Equals(r.Name, roleName, StringComparison.OrdinalIgnoreCase));
            if (role is null)
            {
                continue;
            }

            foreach (var key in keys)
            {
                var permission = store.Permissions.Values.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
                if (permission is null)
                {
                    continue;
                }

                await roles.AddPermissionAsync(role.Id, permission.Id, cancellationToken);
            }

            foreach (var permission in store.Permissions.Values
                .Where(permission => !keys.Contains(permission.Key, StringComparer.Ordinal)))
            {
                await roles.RemovePermissionAsync(role.Id, permission.Id, cancellationToken);
            }
        }
    }
}
