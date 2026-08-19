using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Shared existence guards for Rbac Postgres services.</summary>
public static class RbacGuard
{
    public static async Task EnsureUserExistsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid userId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM users WHERE id = @id LIMIT 1;", connection, transaction);
        cmd.Parameters.AddWithValue("id", userId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        }
    }

    public static async Task EnsureRoleExistsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid roleId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM roles WHERE id = @id LIMIT 1;", connection, transaction);
        cmd.Parameters.AddWithValue("id", roleId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
        }
    }

    public static async Task EnsurePermissionExistsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid permissionId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM permissions WHERE id = @id LIMIT 1;", connection, transaction);
        cmd.Parameters.AddWithValue("id", permissionId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        }
    }

    public static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}