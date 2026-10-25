using Npgsql;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Identity.Infrastructure;

internal static class OrganizationOwnerGuard
{
    public static async Task EnsureActiveUserAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid userId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT status FROM users WHERE id=@user FOR UPDATE;", connection, transaction);
        cmd.Parameters.AddWithValue("user", userId);
        var status = (string?)await cmd.ExecuteScalarAsync(ct);
        if (status is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        if (status != "active") throw new ConflictException(BusinessErrorCodes.Conflict, "Organization owner must be an active user.");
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

    public static AuditLogEntry OwnerRestoredAudit(Guid actorId, Guid orgId, Guid ownerUserId) =>
        new(Guid.NewGuid(), actorId, "organization.owner.restore", "organization", orgId.ToString("N"),
            AuditLog.Metadata(("ownerUserId", ownerUserId)), null, null, DateTime.UtcNow);

    public static bool IsActiveOwner(InMemoryRbacStore store, Guid orgId, Guid userId, InMemoryUserStore? users = null)
    {
        var roleIds = store.Roles.Values
            .Where(role => role.Name == "org_owner" && role.Scope == "organization")
            .Select(role => role.Id)
            .ToHashSet();
        return store.OrgMembers.TryGetValue((orgId, userId), out var member)
            && member.Status == "active"
            && (users is null || users.Get(userId)?.Status == "active")
            && store.UserRolesByUser.TryGetValue(userId, out var assignments)
            && assignments.Keys.Any(key => key.OrgId == orgId && roleIds.Contains(key.RoleId));
    }

    public static void EnsureOrganizationKeepsActiveOwner(
        InMemoryRbacStore store, Guid orgId, Guid? excludingUserId = null, InMemoryUserStore? users = null)
    {
        if (HasActiveOwner(store, orgId, excludingUserId, users)) return;
        throw MissingOwner();
    }

    public static bool HasActiveOwner(InMemoryRbacStore store, Guid orgId, Guid? excludingUserId = null, InMemoryUserStore? users = null)
    {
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
            && assignments.Keys.Any(key => key.OrgId == orgId && roleIds.Contains(key.RoleId)));
    }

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
                JOIN user_roles ur ON ur.user_id=m.user_id AND ur.org_id=m.org_id
                JOIN roles r ON r.id=ur.role_id
                JOIN users u ON u.id=m.user_id AND u.status='active'
                WHERE m.org_id=@org AND m.user_id=@user AND m.status='active'
                  AND r.name='org_owner' AND r.scope='organization'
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
                JOIN user_roles ur ON ur.user_id=m.user_id AND ur.org_id=m.org_id
                JOIN roles r ON r.id=ur.role_id
                JOIN users u ON u.id=m.user_id AND u.status='active'
                WHERE m.org_id=@org AND m.status='active'
                  AND (@excluding_user IS NULL OR m.user_id<>@excluding_user)
                  AND r.name='org_owner' AND r.scope='organization'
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
            JOIN user_roles ur ON ur.user_id=m.user_id AND ur.org_id=m.org_id
            JOIN roles r ON r.id=ur.role_id
            WHERE m.user_id=@user AND m.status='active'
              AND r.name='org_owner' AND r.scope='organization'
            ORDER BY m.org_id;
            """, connection, transaction))
        {
            memberships.Parameters.AddWithValue("user", userId);
            await using var reader = await memberships.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) organizations.Add(reader.GetGuid(0));
        }

        foreach (var orgId in organizations)
        {
            await LockOrganizationAsync(connection, transaction, orgId, ct);
            await EnsureOrganizationKeepsActiveOwnerAsync(connection, transaction, orgId, userId, ct);
        }
    }

    private static ConflictException MissingOwner() =>
        new(BusinessErrorCodes.Conflict, "Tổ chức phải còn ít nhất một owner đang hoạt động.");
}
