using Npgsql;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Org membership authorization (Step 8).
///
/// Semantics:
///   - IsMemberAsync     = có row organization_members với status khác 'left'
///                         (active hoặc suspended vẫn là member của org).
///   - IsActiveMemberAsync = status == 'active'. Suspended/left → deny mọi
///                         permission org-scoped dù user_roles vẫn còn (dùng trong
///                         AuthorizationDecisionService Bước A).
/// </summary>
public interface IOrgAuthorizationService
{
    Task<bool> IsMemberAsync(string userId, string organizationId);
    Task<bool> IsActiveMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken = default);
}

/// <summary>In-memory org membership lookup (nhánh không có DB, dùng trong test).</summary>
public sealed class InMemoryOrgAuthorizationService : IOrgAuthorizationService
{
    private readonly InMemoryRbacStore _store;

    public InMemoryOrgAuthorizationService(InMemoryRbacStore store) => _store = store;

    public Task<bool> IsMemberAsync(string userId, string organizationId)
    {
        if (!Guid.TryParse(organizationId, out var orgId) || !Guid.TryParse(userId, out var uid))
        {
            return Task.FromResult(false);
        }

        var member = _store.OrgMembers.TryGetValue((orgId, uid), out var row) ? row : null;
        return Task.FromResult(member is not null && member.Status != "left");
    }

    public Task<bool> IsActiveMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken = default)
    {
        var member = _store.OrgMembers.TryGetValue((orgId, userId), out var row) ? row : null;
        var activeOrg = _store.Organizations.TryGetValue(orgId, out var organization)
            && string.Equals(organization.Status, "active", StringComparison.Ordinal);
        return Task.FromResult(activeOrg && member is not null && string.Equals(member.Status, "active", StringComparison.Ordinal));
    }
}

/// <summary>Postgres org membership lookup qua bảng organization_members.</summary>
public sealed class PostgresOrgAuthorizationService(IConfiguration configuration) : IOrgAuthorizationService
{
    public async Task<bool> IsMemberAsync(string userId, string organizationId)
    {
        if (!Guid.TryParse(organizationId, out var orgId) || !Guid.TryParse(userId, out var uid))
        {
            return false;
        }

        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, CancellationToken.None);
        await using var cmd = new NpgsqlCommand(
            "SELECT 1 FROM organization_members WHERE org_id = @org AND user_id = @user AND status <> 'left' LIMIT 1;",
            connection);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", uid);
        await using var reader = await cmd.ExecuteReaderAsync(CancellationToken.None);
        return await reader.ReadAsync(CancellationToken.None);
    }

    public async Task<bool> IsActiveMemberAsync(Guid userId, Guid orgId, CancellationToken cancellationToken = default)
    {
        await using var connection = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand(
            "SELECT 1 FROM organization_members m JOIN organizations o ON o.id = m.org_id WHERE m.org_id = @org AND m.user_id = @user AND m.status = 'active' AND o.status = 'active' LIMIT 1;",
            connection);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken);
    }
}
