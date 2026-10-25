using Npgsql;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Identity.Infrastructure;

public interface IOrganizationMembershipService
{
    Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default);
    Task<bool> IsMemberAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default);
    Task<OrganizationMemberDto> AddMemberAsync(Guid orgId, AddOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<OrganizationMemberDto> UpdateMemberAsync(Guid orgId, Guid userId, UpdateOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default);
    Task RemoveMemberAsync(Guid orgId, Guid userId, int expectedRowVersion, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationSummaryDto>> ListManageableOrganizationsAsync(Guid actorUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationSummaryDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationUserCandidateDto>> ListUserCandidatesAsync(Guid orgId, CancellationToken cancellationToken = default);
}

public sealed class InMemoryOrganizationMembershipService(InMemoryRbacStore store, InMemoryUserStore users, IAuthorizationDecisionService decisions) : IOrganizationMembershipService
{
    public Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        EnsureOrganizationActive(orgId);
        var result = store.OrgMembers.Where(x => x.Key.OrgId == orgId).Select(x => ToDto(x.Value)).ToList();
        return Task.FromResult<IReadOnlyList<OrganizationMemberDto>>(result);
    }

    public Task<bool> IsMemberAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default)
    {
        EnsureOrganizationActive(orgId);
        return Task.FromResult(store.OrgMembers.TryGetValue((orgId, userId), out var member) && member.Status != "left");
    }

    public async Task<OrganizationMemberDto> AddMemberAsync(Guid orgId, AddOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        if (request.Status is not ("active" or "suspended" or "left")) throw InvalidStatus();
        if (users.Get(request.UserId) is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound);
        var key = (orgId, request.UserId);
        var canManageGlobally = await decisions.HasPermissionAsync(
            actorUserId, "identity.organizations.manage.global", null, cancellationToken);

        lock (store)
        {
            EnsureOrganizationActive(orgId);
            if (store.OrgMembers.TryGetValue(key, out var current))
            {
                if (current.Status != "left") throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
                if (!canManageGlobally) throw new ForbiddenException();
                var now = DateTime.UtcNow;
                var reactivated = current with { Status = request.Status, JoinedAt = now, UpdatedAt = now, RowVersion = current.RowVersion + 1 };
                if (!store.OrgMembers.TryUpdate(key, reactivated, current)) throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
                return ToDto(reactivated);
            }

            if (request.Status == "left" && !canManageGlobally) throw new ForbiddenException();
            var added = new InMemoryRbacStore.OrganizationMemberRow(Guid.NewGuid(), orgId, request.UserId, request.Status, DateTime.UtcNow, DateTime.UtcNow, 1);
            if (!store.OrgMembers.TryAdd(key, added)) throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
            return ToDto(added);
        }
    }

    public async Task<OrganizationMemberDto> UpdateMemberAsync(Guid orgId, Guid userId, UpdateOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        EnsureOrganizationActive(orgId);
        if (request.Status is not ("active" or "suspended" or "left")) throw InvalidStatus();
        if (!store.OrgMembers.TryGetValue((orgId, userId), out var current)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found.");
        if (current.RowVersion != request.ExpectedRowVersion) throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
        if (request.Status != current.Status && actorUserId == userId && (request.Status is "suspended" or "left"))
            throw new ConflictException(BusinessErrorCodes.Conflict, "You cannot suspend or leave your own organization membership.");

        var involvesLeft = current.Status == "left" || request.Status == "left";
        var canChangeStatus = involvesLeft
            ? await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken)
            : await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", orgId, cancellationToken)
                || await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken);
        if (!canChangeStatus)
            throw new ForbiddenException();

        lock (store)
        {
            EnsureOrganizationActive(orgId);
            if (!store.OrgMembers.TryGetValue((orgId, userId), out var latest) || latest.RowVersion != request.ExpectedRowVersion)
                throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
            if (latest.Status == request.Status) return ToDto(latest);
            if (latest.Status == "active" && request.Status != "active" && OrganizationOwnerGuard.IsActiveOwner(store, orgId, userId, users))
                OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(store, orgId, userId, users);
            var updated = latest with { Status = request.Status, UpdatedAt = DateTime.UtcNow, RowVersion = latest.RowVersion + 1 };
            if (!store.OrgMembers.TryUpdate((orgId, userId), updated, latest)) throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
            return ToDto(updated);
        }
    }

    public async Task RemoveMemberAsync(Guid orgId, Guid userId, int expectedRowVersion, Guid actorUserId, CancellationToken cancellationToken = default)
        => _ = await UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", expectedRowVersion), actorUserId, cancellationToken);

    public async Task<IReadOnlyList<OrganizationSummaryDto>> ListManageableOrganizationsAsync(Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var result = new List<OrganizationSummaryDto>();
        foreach (var org in store.Organizations)
            if (org.Value.Status == "active" && await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", org.Key, cancellationToken))
                result.Add(new OrganizationSummaryDto(org.Key, org.Value.DisplayName, org.Value.Slug, org.Value.Status));
        return result.OrderBy(x => x.DisplayName).ToList();
    }

    public Task<IReadOnlyList<OrganizationSummaryDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<OrganizationSummaryDto>>(store.OrgMembers
            .Where(x => x.Key.UserId == userId && x.Value.Status == "active" && store.Organizations.TryGetValue(x.Key.OrgId, out var org) && org.Status == "active")
            .Select(x => new OrganizationSummaryDto(x.Key.OrgId, store.Organizations[x.Key.OrgId].DisplayName, store.Organizations[x.Key.OrgId].Slug, "active"))
            .OrderBy(x => x.DisplayName).ToList());

    public Task<IReadOnlyList<OrganizationUserCandidateDto>> ListUserCandidatesAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        EnsureOrganizationActive(orgId);
        var result = users.Users.Values
            .Where(u => !store.OrgMembers.TryGetValue((orgId, u.Id), out var member) || member.Status == "left")
            .Select(u => new OrganizationUserCandidateDto(u.Id, u.Email, u.DisplayName, u.Status))
            .OrderBy(u => u.DisplayName ?? u.Email)
            .ToList();
        return Task.FromResult<IReadOnlyList<OrganizationUserCandidateDto>>(result);
    }

    private void EnsureOrganizationActive(Guid orgId) { if (!store.Organizations.TryGetValue(orgId, out var org)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found."); if (org.Status != "active") throw new ConflictException(BusinessErrorCodes.Conflict, "Organization is disabled."); }
    private static ValidationException InvalidStatus() => new(BusinessErrorCodes.ValidationError, "Status must be active, suspended or left.");
    private OrganizationMemberDto ToDto(InMemoryRbacStore.OrganizationMemberRow row) { var user = users.Get(row.UserId); return new(row.Id, row.OrgId, row.UserId, user?.Email, user?.DisplayName, row.Status, row.JoinedAt, row.UpdatedAt, row.RowVersion); }
}

public sealed class PostgresOrganizationMembershipService(IConfiguration configuration, IAuthorizationDecisionService decisions) : IOrganizationMembershipService
{
    public async Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, null, orgId, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT m.id,m.org_id,m.user_id,u.email,u.display_name,m.status,m.joined_at,m.updated_at,m.row_version FROM organization_members m JOIN users u ON u.id=m.user_id WHERE m.org_id=@org ORDER BY u.display_name,u.email", c);
        cmd.Parameters.AddWithValue("org", orgId);
        return await ReadManyAsync(cmd, cancellationToken);
    }

    public async Task<bool> IsMemberAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, null, orgId, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM organization_members WHERE org_id=@org AND user_id=@user AND status <> 'left'", c);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        return await cmd.ExecuteScalarAsync(cancellationToken) is not null;
    }

    public async Task<OrganizationMemberDto> AddMemberAsync(Guid orgId, AddOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        ValidateStatus(request.Status);
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var tx = await c.BeginTransactionAsync(cancellationToken);
        await OrganizationOwnerGuard.LockOrganizationAsync(c, tx, orgId, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, tx, orgId, cancellationToken);
        await EnsureUserAsync(c, tx, request.UserId, cancellationToken);
        string? currentStatus;
        await using (var current = new NpgsqlCommand("SELECT status FROM organization_members WHERE org_id=@org AND user_id=@user FOR UPDATE", c, tx))
        {
            current.Parameters.AddWithValue("org", orgId);
            current.Parameters.AddWithValue("user", request.UserId);
            currentStatus = (string?)await current.ExecuteScalarAsync(cancellationToken);
        }
        if (currentStatus is not null && currentStatus != "left")
            throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
        if ((currentStatus == "left" || request.Status == "left")
            && !await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken))
            throw new ForbiddenException();

        await using var cmd = new NpgsqlCommand("INSERT INTO organization_members(id,org_id,user_id,status,joined_at,updated_at,row_version) VALUES(@id,@org,@user,@status,now(),now(),1) ON CONFLICT (org_id,user_id) DO UPDATE SET status=EXCLUDED.status,joined_at=now(),updated_at=now(),row_version=organization_members.row_version+1 WHERE organization_members.status='left' RETURNING id,org_id,user_id,(SELECT email FROM users WHERE id=@user),(SELECT display_name FROM users WHERE id=@user),status,joined_at,updated_at,row_version", c, tx);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("org", orgId); cmd.Parameters.AddWithValue("user", request.UserId); cmd.Parameters.AddWithValue("status", request.Status);
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
            var member = Read(reader);
            await reader.CloseAsync();
            await tx.CommitAsync(cancellationToken);
            return member;
        }
        catch (PostgresException ex) when (ex.SqlState == "23505") { throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization."); }
    }

    public async Task<OrganizationMemberDto> UpdateMemberAsync(Guid orgId, Guid userId, UpdateOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        ValidateStatus(request.Status);
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var tx = await c.BeginTransactionAsync(cancellationToken);
        await OrganizationOwnerGuard.LockOrganizationAsync(c, tx, orgId, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, tx, orgId, cancellationToken);

        OrganizationMemberDto current;
        await using (var currentCommand = new NpgsqlCommand(
            "SELECT id,org_id,user_id,(SELECT email FROM users WHERE id=@user),(SELECT display_name FROM users WHERE id=@user),status,joined_at,updated_at,row_version FROM organization_members WHERE org_id=@org AND user_id=@user FOR UPDATE",
            c, tx))
        {
            currentCommand.Parameters.AddWithValue("org", orgId);
            currentCommand.Parameters.AddWithValue("user", userId);
            await using var reader = await currentCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found.");
            current = Read(reader);
        }
        if (current.RowVersion != request.ExpectedRowVersion)
            throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
        if (request.Status != current.Status && actorUserId == userId && (request.Status is "suspended" or "left"))
            throw new ConflictException(BusinessErrorCodes.Conflict, "You cannot suspend or leave your own organization membership.");

        var involvesLeft = current.Status == "left" || request.Status == "left";
        var canChangeStatus = involvesLeft
            ? await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken)
            : await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", orgId, cancellationToken)
                || await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken);
        if (!canChangeStatus)
            throw new ForbiddenException();
        if (current.Status == request.Status)
        {
            await tx.CommitAsync(cancellationToken);
            return current;
        }
        if (current.Status == "active" && request.Status != "active"
            && await OrganizationOwnerGuard.IsActiveOwnerAsync(c, tx, orgId, userId, cancellationToken))
            await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(c, tx, orgId, userId, cancellationToken);

        await using var cmd = new NpgsqlCommand(
            "UPDATE organization_members SET status=@status,updated_at=now(),row_version=row_version+1 WHERE org_id=@org AND user_id=@user AND row_version=@version RETURNING id,org_id,user_id,(SELECT email FROM users WHERE id=@user),(SELECT display_name FROM users WHERE id=@user),status,joined_at,updated_at,row_version",
            c, tx);
        cmd.Parameters.AddWithValue("org", orgId); cmd.Parameters.AddWithValue("user", userId); cmd.Parameters.AddWithValue("status", request.Status); cmd.Parameters.AddWithValue("version", request.ExpectedRowVersion);
        await using var updatedReader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await updatedReader.ReadAsync(cancellationToken)) throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
        var updated = Read(updatedReader);
        await updatedReader.CloseAsync();
        await tx.CommitAsync(cancellationToken);
        return updated;
    }

    public async Task RemoveMemberAsync(Guid orgId, Guid userId, int expectedRowVersion, Guid actorUserId, CancellationToken cancellationToken = default) => _ = await UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", expectedRowVersion), actorUserId, cancellationToken);

    public async Task<IReadOnlyList<OrganizationSummaryDto>> ListManageableOrganizationsAsync(Guid actorUserId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT id,display_name,slug,status FROM organizations WHERE status='active' ORDER BY display_name", c);
        var all = new List<OrganizationSummaryDto>(); await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) all.Add(new(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3)));
        var allowed = new List<OrganizationSummaryDto>(); foreach (var org in all) if (await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", org.Id, cancellationToken)) allowed.Add(org); return allowed;
    }

    public async Task<IReadOnlyList<OrganizationSummaryDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT o.id,o.display_name,o.slug,o.status FROM organizations o JOIN organization_members m ON m.org_id=o.id WHERE m.user_id=@user AND m.status='active' AND o.status='active' ORDER BY o.display_name", c);
        cmd.Parameters.AddWithValue("user", userId);
        var result = new List<OrganizationSummaryDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new(reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3)));
        return result;
    }

    public async Task<IReadOnlyList<OrganizationUserCandidateDto>> ListUserCandidatesAsync(Guid orgId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, null, orgId, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT u.id,u.email,u.display_name,u.status FROM users u WHERE NOT EXISTS (SELECT 1 FROM organization_members m WHERE m.org_id=@org AND m.user_id=u.id AND m.status <> 'left') ORDER BY u.display_name,u.email", c);
        cmd.Parameters.AddWithValue("org", orgId);
        var result = new List<OrganizationUserCandidateDto>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3)));
        return result;
    }

    private static async Task EnsureUserAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct) { await using var cmd = new NpgsqlCommand("SELECT 1 FROM users WHERE id=@id", c, tx); cmd.Parameters.AddWithValue("id", id); if (await cmd.ExecuteScalarAsync(ct) is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound); }
    private static async Task EnsureMembershipExistsAsync(NpgsqlConnection c, Guid org, Guid user, CancellationToken ct) { await using var cmd = new NpgsqlCommand("SELECT 1 FROM organization_members WHERE org_id=@org AND user_id=@user", c); cmd.Parameters.AddWithValue("org", org); cmd.Parameters.AddWithValue("user", user); if (await cmd.ExecuteScalarAsync(ct) is null) throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found."); }
    private static void ValidateStatus(string status) { if (status is not ("active" or "suspended" or "left")) throw new ValidationException(BusinessErrorCodes.ValidationError, "Status must be active, suspended or left."); }
    private static async Task<List<OrganizationMemberDto>> ReadManyAsync(NpgsqlCommand cmd, CancellationToken ct) { var result = new List<OrganizationMemberDto>(); await using var r = await cmd.ExecuteReaderAsync(ct); while (await r.ReadAsync(ct)) result.Add(Read(r)); return result; }
    private static OrganizationMemberDto Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), RbacGuard.Utc(r.GetDateTime(6)), RbacGuard.Utc(r.GetDateTime(7)), r.GetInt32(8));
}
