using Npgsql;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Identity.Infrastructure;

public static class ImportOwnerCheck
{
    public static async Task<bool> IsActiveAsync(IServiceProvider services, Guid org, Guid owner, CancellationToken ct)
    {
        if (services.GetService<InMemoryRbacStore>() is { } store)
            return OrganizationOwnerGuard.IsActiveOwner(store, org, owner, services.GetRequiredService<InMemoryUserStore>());

        await using var connection = await PostgresConnectionFactory.OpenAsync(services.GetRequiredService<IConfiguration>(), ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        return await OrganizationOwnerGuard.IsActiveOwnerAsync(connection, tx, org, owner, ct);
    }
}

internal static class OrganizationOwnerGuard
{
    internal const string OwnerPermission = "identity.roles.manage.org";

    public static async Task EnsureActiveUserAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT status FROM users WHERE id=@user FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("user", userId);
        var status = (string?)await cmd.ExecuteScalarAsync(ct);
        if (status is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        if (status != "active") throw new ConflictException(BusinessErrorCodes.OrganizationOwnerInvariantViolation, "Organization owner must be an active user.");
    }

    public static async Task<bool> IsOwnerRoleAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM roles WHERE id=@role AND name='org_owner' AND scope='organization');", connection, transaction);
        cmd.Parameters.AddWithValue("role", roleId);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public static bool IsOwnerRole(InMemoryRbacStore store, Guid roleId) =>
        store.Roles.TryGetValue(roleId, out var role) && role.Name == "org_owner" && role.Scope == "organization";

    public static bool RoleGrantsOwnerPermission(InMemoryRbacStore store, Guid roleId)
    {
        var permissionId = store.Permissions.Values.FirstOrDefault(permission =>
            permission.Key == OwnerPermission && (permission.Scope is "organization" or "both"))?.Id;
        return permissionId is { } id
            && store.Roles.TryGetValue(roleId, out var role) && role.Scope == "organization"
            && store.RolePermissions.TryGetValue(roleId, out var permissions)
            && permissions.Contains(id);
    }

    public static async Task<bool> RoleGrantsOwnerPermissionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid roleId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS(SELECT 1 FROM role_permissions rp JOIN roles r ON r.id=rp.role_id AND r.scope='organization' JOIN permissions p ON p.id=rp.permission_id WHERE rp.role_id=@role AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both'));",
            connection, transaction);
        cmd.Parameters.AddWithValue("role", roleId);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public static AuditLogEntry OwnerRestoredAudit(Guid actorId, Guid orgId, Guid ownerUserId) =>
        new(Guid.NewGuid(), actorId, "organization.owner.restore", "organization", orgId.ToString("N"),
            AuditLog.Metadata(("ownerUserId", ownerUserId)), null, null, DateTime.UtcNow);

    public static bool IsActiveOwner(InMemoryRbacStore store, Guid orgId, Guid userId, InMemoryUserStore? users = null)
    {
        if (!store.Organizations.TryGetValue(orgId, out var organization) || organization.Status != "active") return false;
        var roleIds = store.Roles.Values
            .Where(role => role.Name == "org_owner" && role.Scope == "organization")
            .Select(role => role.Id)
            .ToHashSet();
        return store.OrgMembers.TryGetValue((orgId, userId), out var member)
            && member.Status == "active"
            && (users is null || users.Get(userId)?.Status == "active")
            && store.UserRolesByUser.TryGetValue(userId, out var assignments)
            && assignments.Keys.Any(key => key.OrgId == orgId && roleIds.Contains(key.RoleId))
            && HasEffectiveOwnerPermission(store, orgId, userId);
    }

    public static void EnsureOrganizationKeepsActiveOwner(
        InMemoryRbacStore store, Guid orgId, Guid? excludingUserId = null, InMemoryUserStore? users = null)
    {
        if (HasActiveOwner(store, orgId, excludingUserId, users)) return;
        throw MissingOwner();
    }

    public static bool HasActiveOwner(InMemoryRbacStore store, Guid orgId, Guid? excludingUserId = null, InMemoryUserStore? users = null)
    {
        if (!store.Organizations.TryGetValue(orgId, out var organization) || organization.Status != "active") return false;
        var roleIds = store.Roles.Values
            .Where(role => role.Name == "org_owner" && role.Scope == "organization")
            .Select(role => role.Id)
            .ToHashSet();
        return store.OrgMembers.Any(pair =>
            pair.Key.OrgId == orgId
            && pair.Key.UserId != excludingUserId
            && pair.Value.Status == "active"
            && (users is null || users.Get(pair.Key.UserId)?.Status == "active")
            && store.UserRolesByUser.TryGetValue(pair.Key.UserId, out var assignments)
            && assignments.Keys.Any(key => key.OrgId == orgId && roleIds.Contains(key.RoleId))
            && HasEffectiveOwnerPermission(store, orgId, pair.Key.UserId));
    }

    private static bool HasEffectiveOwnerPermission(InMemoryRbacStore store, Guid orgId, Guid userId)
    {
        var permissionId = store.Permissions.Values.FirstOrDefault(permission =>
            permission.Key == OwnerPermission && (permission.Scope is "organization" or "both"))?.Id;
        if (permissionId is null) return false;
        if (store.UserPermissionsByUser.TryGetValue(userId, out var overrides))
        {
            var orgOverrides = overrides.Values.Where(row => row.PermissionId == permissionId && row.OrgId == orgId).ToList();
            if (orgOverrides.Any(row => row.Effect == "deny")) return false;
            if (orgOverrides.Any(row => row.Effect == "allow")) return true;
        }

        return HasRoleManagementPermission(store, orgId, userId, permissionId.Value);
    }

    public static bool HasRoleManagementPermission(InMemoryRbacStore store, Guid orgId, Guid userId)
    {
        var permissionId = store.Permissions.Values.FirstOrDefault(permission =>
            permission.Key == OwnerPermission && (permission.Scope is "organization" or "both"))?.Id;
        return permissionId is { } id && HasRoleManagementPermission(store, orgId, userId, id);
    }

    private static bool HasRoleManagementPermission(InMemoryRbacStore store, Guid orgId, Guid userId, Guid permissionId) =>
        store.UserRolesByUser.TryGetValue(userId, out var assignments)
        && assignments.Keys
            .Where(key => key.OrgId == orgId)
            .Any(key => store.Roles.TryGetValue(key.RoleId, out var role) && role.Scope == "organization"
                && store.RolePermissions.TryGetValue(key.RoleId, out var permissions) && permissions.Contains(permissionId));

    public static void EnsureUserCanBeDeactivated(InMemoryRbacStore store, InMemoryUserStore users, Guid userId)
    {
        if (users.Get(userId)?.Status != "active") return;
        foreach (var membership in store.OrgMembers.Where(pair => pair.Key.UserId == userId && pair.Value.Status == "active"))
        {
            if (IsActiveOwner(store, membership.Key.OrgId, userId, users))
                EnsureOrganizationKeepsActiveOwner(store, membership.Key.OrgId, userId, users);
        }
    }

    public static async Task<string> LockOrganizationAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT status FROM organizations WHERE id=@org FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("org", orgId);
        var status = (string?)await cmd.ExecuteScalarAsync(ct);
        return status ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found.");
    }

    public static async Task<bool> IsActiveOwnerAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM organization_members m
                JOIN organizations o ON o.id=m.org_id AND o.status='active'
                JOIN user_roles owner_role ON owner_role.user_id=m.user_id AND owner_role.org_id=m.org_id
                JOIN roles owner ON owner.id=owner_role.role_id AND owner.name='org_owner' AND owner.scope='organization'
                JOIN users u ON u.id=m.user_id AND u.status='active'
                WHERE m.org_id=@org AND m.user_id=@user AND m.status='active'
                  AND (
                    EXISTS (
                      SELECT 1 FROM user_roles ur
                      JOIN roles grant_role ON grant_role.id=ur.role_id AND grant_role.scope='organization'
                      JOIN role_permissions rp ON rp.role_id=ur.role_id
                      JOIN permissions p ON p.id=rp.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                      WHERE ur.user_id=m.user_id AND ur.org_id=m.org_id
                    )
                    OR EXISTS (
                      SELECT 1 FROM user_permissions up
                      JOIN permissions p ON p.id=up.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                      WHERE up.user_id=m.user_id AND up.org_id=m.org_id AND up.effect='allow'
                    )
                  )
                  AND NOT EXISTS (
                    SELECT 1 FROM user_permissions up
                    JOIN permissions p ON p.id=up.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                    WHERE up.user_id=m.user_id AND up.org_id=m.org_id AND up.effect='deny'
                  )
            );
            """, connection, transaction);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public static async Task<bool> HasRoleManagementPermissionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM user_roles ur
                JOIN roles grant_role ON grant_role.id=ur.role_id AND grant_role.scope='organization'
                JOIN role_permissions rp ON rp.role_id=ur.role_id
                JOIN permissions p ON p.id=rp.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                WHERE ur.org_id=@org AND ur.user_id=@user
            );
            """, connection, transaction);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public static async Task EnsureOrganizationKeepsActiveOwnerAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId,
        Guid? excludingUserId, CancellationToken ct)
    {
        if (await HasActiveOwnerAsync(connection, transaction, orgId, excludingUserId, ct)) return;
        throw MissingOwner();
    }

    public static async Task<bool> HasActiveOwnerAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orgId,
        Guid? excludingUserId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1 FROM organization_members m
                JOIN organizations o ON o.id=m.org_id AND o.status='active'
                JOIN user_roles owner_role ON owner_role.user_id=m.user_id AND owner_role.org_id=m.org_id
                JOIN roles owner ON owner.id=owner_role.role_id AND owner.name='org_owner' AND owner.scope='organization'
                JOIN users u ON u.id=m.user_id AND u.status='active'
                WHERE m.org_id=@org AND m.status='active'
                  AND (@excluding_user IS NULL OR m.user_id<>@excluding_user)
                  AND (
                    EXISTS (
                      SELECT 1 FROM user_roles ur
                      JOIN roles grant_role ON grant_role.id=ur.role_id AND grant_role.scope='organization'
                      JOIN role_permissions rp ON rp.role_id=ur.role_id
                      JOIN permissions p ON p.id=rp.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                      WHERE ur.user_id=m.user_id AND ur.org_id=m.org_id
                    )
                    OR EXISTS (
                      SELECT 1 FROM user_permissions up
                      JOIN permissions p ON p.id=up.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                      WHERE up.user_id=m.user_id AND up.org_id=m.org_id AND up.effect='allow'
                    )
                  )
                  AND NOT EXISTS (
                    SELECT 1 FROM user_permissions up
                    JOIN permissions p ON p.id=up.permission_id AND p.key='identity.roles.manage.org' AND p.scope IN ('organization','both')
                    WHERE up.user_id=m.user_id AND up.org_id=m.org_id AND up.effect='deny'
                  )
            );
            """, connection, transaction);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("excluding_user", (object?)excludingUserId ?? DBNull.Value);
        return (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
    }

    public static async Task EnsureUserCanBeDeactivatedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        await using (var user = new NpgsqlCommand("SELECT status FROM users WHERE id=@user FOR UPDATE;", connection, transaction))
        {
            user.Parameters.AddWithValue("user", userId);
            if (!string.Equals((string?)await user.ExecuteScalarAsync(ct), "active", StringComparison.Ordinal)) return;
        }

        var organizations = new List<Guid>();
        await using (var memberships = new NpgsqlCommand(
            """
            SELECT DISTINCT m.org_id
            FROM organization_members m
            JOIN organizations o ON o.id=m.org_id AND o.status='active'
            WHERE m.user_id=@user AND m.status='active'
            ORDER BY m.org_id;
            """, connection, transaction))
        {
            memberships.Parameters.AddWithValue("user", userId);
            await using var reader = await memberships.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) organizations.Add(reader.GetGuid(0));
        }

        foreach (var orgId in organizations) await LockOrganizationAsync(connection, transaction, orgId, ct);

        foreach (var orgId in organizations)
        {
            if (await IsActiveOwnerAsync(connection, transaction, orgId, userId, ct))
                await EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, orgId, userId, ct);
        }
    }

    private static ConflictException MissingOwner() =>
        new(BusinessErrorCodes.OrganizationOwnerInvariantViolation, "Tổ chức phải còn ít nhất một owner có quyền quản trị đang hoạt động.");
}
