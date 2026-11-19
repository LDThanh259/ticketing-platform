using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>Shared existence guards for Rbac Postgres services.</summary>
public static class RbacGuard
{
    /// <summary>
    /// Role scope an assignment must carry for the given org scope: a global assignment
    /// (null org) carries global roles, an org assignment carries organization roles.
    /// A mismatch can never grant anything, so every read path filters on it.
    /// </summary>
    public static string ExpectedRoleScope(Guid? orgId) => orgId is null ? "global" : "organization";

    /// <summary>
    /// True when a role's scope is usable for an assignment at <paramref name="orgId"/>.
    /// Keep this as the single definition: the permission-set builder, its cache
    /// validator and the role-id lookups must agree, otherwise a cached set and its
    /// version list describe different assignments.
    /// </summary>
    public static bool IsRoleScopeCompatible(string? roleScope, Guid? orgId) =>
        string.Equals(roleScope, ExpectedRoleScope(orgId), StringComparison.Ordinal);

    public static void EnsureOrganizationActive(InMemoryRbacStore store, Guid orgId)
    {
        if (!store.Organizations.TryGetValue(orgId, out var org))
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found.");
        if (!string.Equals(org.Status, "active", StringComparison.Ordinal))
            throw new ConflictException(BusinessErrorCodes.Conflict, "Organization is disabled.");
    }

    public static void EnsureNotLeftMember(InMemoryRbacStore store, Guid orgId, Guid userId)
    {
        if (!store.OrgMembers.TryGetValue((orgId, userId), out var member) || member.Status == "left")
            throw new NotFoundException(BusinessErrorCodes.NotFound, "An organization membership is required for this assignment.");
    }

    public static async Task EnsureNotLeftMemberAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT status FROM organization_members WHERE org_id=@org AND user_id=@user FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        var status = (string?)await cmd.ExecuteScalarAsync(ct);
        if (status is null || status == "left")
            throw new NotFoundException(BusinessErrorCodes.NotFound, "An organization membership is required for this assignment.");
    }

    public static async Task EnsurePermissionScopeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid permissionId, Guid? orgId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT scope FROM permissions WHERE id=@id;", connection, transaction);
        cmd.Parameters.AddWithValue("id", permissionId);
        var scope = (string?)await cmd.ExecuteScalarAsync(ct);
        if (scope is null) throw new NotFoundException(BusinessErrorCodes.NotFound, "Permission not found.");
        if (scope is not ("global" or "organization" or "both")
            || (scope == "global" && orgId is not null)
            || (scope == "organization" && orgId is null))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "Permission scope does not match assignment scope.");
    }

    public static async Task EnsureOrganizationActiveAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid orgId, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT status FROM organizations WHERE id=@id", connection, transaction);
        cmd.Parameters.AddWithValue("id", orgId);
        var status = (string?)await cmd.ExecuteScalarAsync(cancellationToken);
        if (status is null) throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found.");
        if (!string.Equals(status, "active", StringComparison.Ordinal)) throw new ConflictException(BusinessErrorCodes.Conflict, "Organization is disabled.");
    }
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

    public static async Task LockUserAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT id FROM users WHERE id=@id FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("id", userId);
        if (await cmd.ExecuteScalarAsync(ct) is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound);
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

    public static async Task LockRoleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT id FROM roles WHERE id=@id FOR KEY SHARE;", connection, transaction);
        cmd.Parameters.AddWithValue("id", roleId);
        if (await cmd.ExecuteScalarAsync(ct) is null)
            throw new NotFoundException(BusinessErrorCodes.NotFound, "Role not found.");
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
