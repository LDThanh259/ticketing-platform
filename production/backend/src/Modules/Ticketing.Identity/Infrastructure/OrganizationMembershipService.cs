using Npgsql;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Identity.Infrastructure;

public interface IOrganizationMembershipService
{
    Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default, bool includeLeft = false);
    Task<bool> IsMemberAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default);
    Task<OrganizationMemberDto> AddMemberAsync(Guid orgId, AddOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<OrganizationMemberDto> UpdateMemberAsync(Guid orgId, Guid userId, UpdateOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default);
    Task RemoveMemberAsync(Guid orgId, Guid userId, int expectedRowVersion, Guid actorUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationSummaryDto>> ListManageableOrganizationsAsync(Guid actorUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationSummaryDto>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationUserCandidateDto>> ListUserCandidatesAsync(Guid orgId, CancellationToken cancellationToken = default);
    /// <summary>Trạng thái và lần tham gia hiện tại; null khi chưa từng là thành viên hoặc tổ chức không hoạt động.</summary>
    Task<Ticketing.Core.Contracts.OrganizationMembershipSnapshot?> GetSnapshotAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default);
    /// <summary>Mọi tư cách chưa rời của một người ở các tổ chức đang hoạt động.</summary>
    Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsForUserAsync(Guid userId, CancellationToken cancellationToken = default);
    /// <summary>Snapshot của nhiều người trong một tổ chức đang hoạt động, một lượt đọc.</summary>
    Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsAsync(Guid orgId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thành viên đang hoạt động có quyền <paramref name="permissionKey"/> ở tổ chức, cùng kết quả
    /// với <see cref="IAuthorizationDecisionService.HasPermissionAsync"/> cho từng người.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListActiveUserIdsWithPermissionAsync(Guid orgId, string permissionKey, CancellationToken cancellationToken = default);
}

public sealed class InMemoryOrganizationMembershipService(InMemoryRbacStore store, InMemoryUserStore users, IAuthorizationDecisionService decisions, IAuditLogService? audit = null, Ticketing.Infrastructure.Outbox.IOutboxRepository? outbox = null) : IOrganizationMembershipService
{
    public Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default, bool includeLeft = false)
    {
        EnsureOrganizationActive(orgId);
        var result = store.OrgMembers.Where(x => x.Key.OrgId == orgId && (includeLeft || x.Value.Status != "left")).Select(x => ToDto(x.Value)).ToList();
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
        var canManageGlobally = await decisions.HasPermissionAsync(
            actorUserId, "identity.organizations.manage.global", null, cancellationToken);
        if (!canManageGlobally) throw new ForbiddenException();
        var key = (orgId, request.UserId);
        (Guid RoleId, Guid? OrgId)[] rolesToRemove = [];
        InMemoryRbacStore.UserPermissionRow[] permissionsToRemove = [];
        string? previousStatus = null;
        OrganizationMemberDto added;
        lock (store)
        {
            EnsureOrganizationActive(orgId);
            if (store.OrgMembers.TryGetValue(key, out var current))
            {
                if (current.Status != "left") throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
                previousStatus = current.Status;
                var now = DateTime.UtcNow;
                var reactivated = OrganizationMemberTransition.Apply(current, request.Status, now) with { JoinedAt = now };
                if (!store.OrgMembers.TryUpdate(key, reactivated, current)) throw new ConflictException(BusinessErrorCodes.Conflict, "Membership was modified by another request.");
                added = ToDto(reactivated);
            }
            else
            {
                var newMember = OrganizationMemberTransition.New(orgId, request.UserId, request.Status, DateTime.UtcNow);
                if (!store.OrgMembers.TryAdd(key, newMember)) throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
                added = ToDto(newMember);
            }

            if (store.UserRolesByUser.TryGetValue(request.UserId, out var assignments))
            {
                rolesToRemove = assignments.Keys.Where(item => item.OrgId == orgId).ToArray();
                foreach (var assignment in rolesToRemove) assignments.TryRemove(assignment, out _);
            }
            if (store.UserPermissionsByUser.TryGetValue(request.UserId, out var overrides))
            {
                permissionsToRemove = overrides.Values.Where(row => row.OrgId == orgId).ToArray();
                foreach (var row in permissionsToRemove) overrides.TryRemove((row.PermissionId, row.OrgId), out _);
            }
        }
        if (audit is not null)
        {
            await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "organization.member.add", request.UserId,
                AuditLog.Metadata(("orgId", orgId), ("status", request.Status), ("previousStatus", previousStatus))), cancellationToken);
            foreach (var assignment in rolesToRemove)
                await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "role.remove", request.UserId,
                    AuditLog.Metadata(("roleId", assignment.RoleId), ("orgId", orgId), ("reason", "membership.added"))), cancellationToken);
            foreach (var assignment in permissionsToRemove)
                await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "permission.remove", request.UserId,
                    AuditLog.Metadata(("permissionId", assignment.PermissionId), ("orgId", orgId), ("effect", assignment.Effect), ("reason", "membership.added"))), cancellationToken);
        }
        return added;
    }

    public async Task<OrganizationMemberDto> UpdateMemberAsync(Guid orgId, Guid userId, UpdateOrganizationMemberRequest request, Guid actorUserId, CancellationToken cancellationToken = default)
    {
        EnsureOrganizationActive(orgId);
        if (request.Status is not ("active" or "suspended" or "left")) throw InvalidStatus();
        if (!store.OrgMembers.TryGetValue((orgId, userId), out var current)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found.");
        if (current.RowVersion != request.ExpectedRowVersion) throw new ConflictException(BusinessErrorCodes.MembershipVersionConflict, "Membership was modified by another request.");
        if (request.Status != current.Status && actorUserId == userId && (request.Status is "suspended" or "left"))
            throw new ConflictException(BusinessErrorCodes.MembershipSelfChangeForbidden, "You cannot suspend or leave your own organization membership.");

        var involvesLeft = current.Status == "left" || request.Status == "left";
        var canChangeStatus = involvesLeft
            ? await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken)
            : await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", orgId, cancellationToken);
        if (!canChangeStatus)
            throw new ForbiddenException();

        OrganizationMemberDto updated;
        (Guid RoleId, Guid? OrgId)[] rolesToRemove = [];
        InMemoryRbacStore.UserPermissionRow[] permissionsToRemove = [];
        int? leftGeneration = null;
        lock (store)
        {
            EnsureOrganizationActive(orgId);
            if (!store.OrgMembers.TryGetValue((orgId, userId), out var latest) || latest.RowVersion != request.ExpectedRowVersion)
                throw new ConflictException(BusinessErrorCodes.MembershipVersionConflict, "Membership was modified by another request.");
            if (latest.Status == request.Status) return ToDto(latest);
            if (latest.Status == "active" && request.Status != "active" && OrganizationOwnerGuard.IsActiveOwner(store, orgId, userId, users))
                OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(store, orgId, userId, users);
            var updatedRow = OrganizationMemberTransition.Apply(latest, request.Status, DateTime.UtcNow);
            if (!store.OrgMembers.TryUpdate((orgId, userId), updatedRow, latest)) throw new ConflictException(BusinessErrorCodes.MembershipVersionConflict, "Membership was modified by another request.");
            if (latest.Status == "left" || request.Status == "left")
            {
                if (store.UserRolesByUser.TryGetValue(userId, out var roles))
                {
                    rolesToRemove = roles.Keys.Where(key => key.OrgId == orgId).ToArray();
                    foreach (var key in rolesToRemove) roles.TryRemove(key, out _);
                }
                if (store.UserPermissionsByUser.TryGetValue(userId, out var overrides))
                {
                    permissionsToRemove = overrides.Values.Where(row => row.OrgId == orgId).ToArray();
                    foreach (var row in permissionsToRemove) overrides.TryRemove((row.PermissionId, row.OrgId), out _);
                }
            }
            updated = ToDto(updatedRow);
            leftGeneration = request.Status == "left" ? updatedRow.MembershipGeneration : null;
        }
        if (outbox is not null && leftGeneration is int generation)
            await outbox.WriteAsync(OrganizationMemberLeftOutbox.AggregateType, $"{orgId:D}:{userId:D}",
                Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.OrganizationMemberLeft,
                OrganizationMemberLeftOutbox.Payload(orgId, userId, generation, actorUserId), cancellationToken);
        if (audit is not null)
        {
            await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "organization.member.status", userId,
                AuditLog.Metadata(("orgId", orgId), ("fromStatus", current.Status), ("toStatus", updated.Status))), cancellationToken);
            foreach (var assignment in rolesToRemove)
                await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "role.remove", userId,
                    AuditLog.Metadata(("roleId", assignment.RoleId), ("orgId", orgId), ("reason", "membership.left"))), cancellationToken);
            foreach (var assignment in permissionsToRemove)
                await audit.WriteAsync(AuditLogEntry.ForUser(actorUserId, "permission.remove", userId,
                    AuditLog.Metadata(("permissionId", assignment.PermissionId), ("orgId", orgId), ("effect", assignment.Effect), ("reason", "membership.left"))), cancellationToken);
        }
        return updated;
    }

    public async Task RemoveMemberAsync(Guid orgId, Guid userId, int expectedRowVersion, Guid actorUserId, CancellationToken cancellationToken = default)
        => _ = await UpdateMemberAsync(orgId, userId, new UpdateOrganizationMemberRequest("left", expectedRowVersion), actorUserId, cancellationToken);

    public async Task<IReadOnlyList<OrganizationSummaryDto>> ListManageableOrganizationsAsync(Guid actorUserId, CancellationToken cancellationToken = default)
    {
        var result = new List<OrganizationSummaryDto>();
        foreach (var org in store.Organizations)
            if (org.Value.Status == "active" && (await decisions.HasPermissionAsync(actorUserId, "identity.users.read.org", org.Key, cancellationToken)
                || await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", org.Key, cancellationToken)))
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

    public Task<Ticketing.Core.Contracts.OrganizationMembershipSnapshot?> GetSnapshotAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult(store.Organizations.TryGetValue(orgId, out var org) && org.Status == "active"
            && store.OrgMembers.TryGetValue((orgId, userId), out var row) ? Snapshot(row) : null);

    public Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>>(store.OrgMembers.Values
            .Where(row => row.UserId == userId && row.Status != "left"
                && store.Organizations.TryGetValue(row.OrgId, out var org) && org.Status == "active")
            .Select(Snapshot).ToList());

    public Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsAsync(Guid orgId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>>(
            store.Organizations.TryGetValue(orgId, out var org) && org.Status == "active"
                ? userIds.Distinct().Select(userId => store.OrgMembers.TryGetValue((orgId, userId), out var row) ? Snapshot(row) : null)
                    .OfType<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>().ToList()
                : []);

    public async Task<IReadOnlyList<Guid>> ListActiveUserIdsWithPermissionAsync(Guid orgId, string permissionKey, CancellationToken cancellationToken = default)
    {
        if (!store.Organizations.TryGetValue(orgId, out var org) || org.Status != "active") return [];
        var result = new List<Guid>();
        foreach (var userId in store.OrgMembers.Where(x => x.Key.OrgId == orgId && x.Value.Status == "active").Select(x => x.Key.UserId).ToArray())
            if (await decisions.HasPermissionAsync(userId, permissionKey, orgId, cancellationToken))
                result.Add(userId);
        return result;
    }

    private static Ticketing.Core.Contracts.OrganizationMembershipSnapshot Snapshot(InMemoryRbacStore.OrganizationMemberRow row)
        => new(row.OrgId, row.UserId, row.Status, row.MembershipGeneration, row.SuspendedAt);

    private void EnsureOrganizationActive(Guid orgId) { if (!store.Organizations.TryGetValue(orgId, out var org)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found."); if (org.Status != "active") throw new ConflictException(BusinessErrorCodes.Conflict, "Organization is disabled."); }
    private static ValidationException InvalidStatus() => new(BusinessErrorCodes.ValidationError, "Status must be active, suspended or left.");
    private OrganizationMemberDto ToDto(InMemoryRbacStore.OrganizationMemberRow row) { var user = users.Get(row.UserId); return new(row.Id, row.OrgId, row.UserId, user?.Email, user?.DisplayName, row.Status, row.JoinedAt, row.UpdatedAt, row.RowVersion); }
}

public sealed class PostgresOrganizationMembershipService(IConfiguration configuration, IAuthorizationDecisionService decisions, IAuditLogService? audit = null, Ticketing.Infrastructure.Outbox.IOutboxRepository? outbox = null, TicketingIdentityOptions? identityOptions = null) : IOrganizationMembershipService
{
    /// <summary>
    /// Một truy vấn cho cả tổ chức thay vì hỏi quyền từng người. Cùng quy tắc với
    /// <see cref="AuthorizationDecisionService.HasPermissionAsync"/>: thành viên active của tổ chức
    /// active; quyền phạm vi tổ chức; có allow từ vai trò tổ chức hoặc gán trực tiếp ở tổ chức đó
    /// và không có deny trực tiếp. Quyền toàn cục được phép dùng ở tổ chức (GlobalPermissionOverrides)
    /// còn tính cả vai trò toàn cục: trường hợp hiếm đó hỏi lần lượt để khỏi lặp lại quy tắc.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> ListActiveUserIdsWithPermissionAsync(Guid orgId, string permissionKey, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        if (identityOptions?.GlobalPermissionOverrides.Contains(permissionKey, StringComparer.Ordinal) != false)
        {
            await using var members = new NpgsqlCommand("SELECT m.user_id FROM organization_members m JOIN organizations o ON o.id=m.org_id WHERE m.org_id=@org AND m.status='active' AND o.status='active'", c);
            members.Parameters.AddWithValue("org", orgId);
            var candidates = new List<Guid>();
            await using (var reader = await members.ExecuteReaderAsync(cancellationToken))
                while (await reader.ReadAsync(cancellationToken)) candidates.Add(reader.GetGuid(0));
            var allowed = new List<Guid>();
            foreach (var userId in candidates)
                if (await decisions.HasPermissionAsync(userId, permissionKey, orgId, cancellationToken)) allowed.Add(userId);
            return allowed;
        }

        await using var cmd = new NpgsqlCommand(
            """
            SELECT m.user_id
            FROM organization_members m
            JOIN organizations o ON o.id = m.org_id AND o.status = 'active'
            JOIN permissions p ON p.key = @key AND p.scope IN ('organization', 'both')
            WHERE m.org_id = @org AND m.status = 'active'
              AND (EXISTS (SELECT 1 FROM user_roles ur
                           JOIN roles r ON r.id = ur.role_id AND r.scope = 'organization'
                           JOIN role_permissions rp ON rp.role_id = r.id AND rp.permission_id = p.id
                           WHERE ur.user_id = m.user_id AND ur.org_id = m.org_id)
                   OR EXISTS (SELECT 1 FROM user_permissions up
                              WHERE up.user_id = m.user_id AND up.org_id = m.org_id
                                AND up.permission_id = p.id AND up.effect = 'allow'))
              AND NOT EXISTS (SELECT 1 FROM user_permissions up
                              WHERE up.user_id = m.user_id AND up.org_id = m.org_id
                                AND up.permission_id = p.id AND up.effect = 'deny');
            """, c);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("key", permissionKey);
        var result = new List<Guid>();
        await using var rows = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await rows.ReadAsync(cancellationToken)) result.Add(rows.GetGuid(0));
        return result;
    }

    public async Task<IReadOnlyList<OrganizationMemberDto>> ListMembersAsync(Guid orgId, CancellationToken cancellationToken = default, bool includeLeft = false)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, null, orgId, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT m.id,m.org_id,m.user_id,u.email,u.display_name,m.status,m.joined_at,m.updated_at,m.row_version FROM organization_members m JOIN users u ON u.id=m.user_id WHERE m.org_id=@org AND (@include_left OR m.status <> 'left') ORDER BY u.display_name,u.email", c);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("include_left", includeLeft);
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
        if (!await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken))
            throw new ForbiddenException();
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var tx = await c.BeginTransactionAsync(cancellationToken);
        await RbacGuard.LockUserAsync(c, tx, request.UserId, cancellationToken);
        await OrganizationOwnerGuard.LockOrganizationAsync(c, tx, orgId, cancellationToken);
        await RbacGuard.EnsureOrganizationActiveAsync(c, tx, orgId, cancellationToken);
        string? currentStatus;
        await using (var current = new NpgsqlCommand("SELECT status FROM organization_members WHERE org_id=@org AND user_id=@user FOR UPDATE", c, tx))
        {
            current.Parameters.AddWithValue("org", orgId);
            current.Parameters.AddWithValue("user", request.UserId);
            currentStatus = (string?)await current.ExecuteScalarAsync(cancellationToken);
        }
        if (currentStatus is not null && currentStatus != "left")
            throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
        await using var cmd = new NpgsqlCommand($"INSERT INTO organization_members(id,org_id,user_id,status,joined_at,updated_at,row_version,suspended_at) VALUES(@id,@org,@user,@status,now(),now(),1,{OrganizationMemberTransition.InsertSuspendedAtSql("@status")}) ON CONFLICT (org_id,user_id) DO UPDATE SET {OrganizationMemberTransition.SetClause("EXCLUDED.status")},joined_at=now() WHERE organization_members.status='left' RETURNING id,org_id,user_id,(SELECT email FROM users WHERE id=@user),(SELECT display_name FROM users WHERE id=@user),status,joined_at,updated_at,row_version", c, tx);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid()); cmd.Parameters.AddWithValue("org", orgId); cmd.Parameters.AddWithValue("user", request.UserId); cmd.Parameters.AddWithValue("status", request.Status);
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new ConflictException(BusinessErrorCodes.Conflict, "User is already a member of this organization.");
            var member = Read(reader);
            await reader.CloseAsync();
            await RemoveOrganizationAssignmentsAsync(c, tx, orgId, request.UserId, actorUserId, cancellationToken);
            if (audit is not null)
                await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "organization.member.add", request.UserId,
                    AuditLog.Metadata(("orgId", orgId), ("status", request.Status), ("previousStatus", currentStatus))), c, tx, cancellationToken);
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
        await RbacGuard.LockUserAsync(c, tx, userId, cancellationToken);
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
            throw new ConflictException(BusinessErrorCodes.MembershipVersionConflict, "Membership was modified by another request.");
        if (request.Status != current.Status && actorUserId == userId && (request.Status is "suspended" or "left"))
            throw new ConflictException(BusinessErrorCodes.MembershipSelfChangeForbidden, "You cannot suspend or leave your own organization membership.");

        var involvesLeft = current.Status == "left" || request.Status == "left";
        var canChangeStatus = involvesLeft
            ? await decisions.HasPermissionAsync(actorUserId, "identity.organizations.manage.global", null, cancellationToken)
            : await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", orgId, cancellationToken);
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
            $"UPDATE organization_members SET {OrganizationMemberTransition.SetClause("@status")} WHERE org_id=@org AND user_id=@user AND row_version=@version RETURNING id,org_id,user_id,(SELECT email FROM users WHERE id=@user),(SELECT display_name FROM users WHERE id=@user),status,joined_at,updated_at,row_version",
            c, tx);
        cmd.Parameters.AddWithValue("org", orgId); cmd.Parameters.AddWithValue("user", userId); cmd.Parameters.AddWithValue("status", request.Status); cmd.Parameters.AddWithValue("version", request.ExpectedRowVersion);
        await using var updatedReader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await updatedReader.ReadAsync(cancellationToken)) throw new ConflictException(BusinessErrorCodes.MembershipVersionConflict, "Membership was modified by another request.");
        var updated = Read(updatedReader);
        await updatedReader.CloseAsync();
        if (current.Status == "left" || request.Status == "left")
            await RemoveOrganizationAssignmentsAsync(c, tx, orgId, userId, actorUserId, cancellationToken);
        if (request.Status == "left" && outbox is not null)
        {
            // Cùng giao dịch: Catalog chỉ thu hồi phân công nội bộ khi việc rời BTC đã commit.
            await using var generationCommand = new NpgsqlCommand(
                "SELECT membership_generation FROM organization_members WHERE org_id=@org AND user_id=@user", c, tx);
            generationCommand.Parameters.AddWithValue("org", orgId);
            generationCommand.Parameters.AddWithValue("user", userId);
            var generation = Convert.ToInt32(await generationCommand.ExecuteScalarAsync(cancellationToken));
            await outbox.WriteAsync(OrganizationMemberLeftOutbox.AggregateType, $"{orgId:D}:{userId:D}",
                Ticketing.Core.Contracts.IntegrationEvents.EventMembershipEventTypes.OrganizationMemberLeft,
                OrganizationMemberLeftOutbox.Payload(orgId, userId, generation, actorUserId), c, tx, cancellationToken);
        }
        if (audit is not null)
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorUserId, "organization.member.status", userId,
                AuditLog.Metadata(("orgId", orgId), ("fromStatus", current.Status), ("toStatus", updated.Status))), c, tx, cancellationToken);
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
        var allowed = new List<OrganizationSummaryDto>(); foreach (var org in all) if (await decisions.HasPermissionAsync(actorUserId, "identity.users.read.org", org.Id, cancellationToken) || await decisions.HasPermissionAsync(actorUserId, "identity.roles.manage.org", org.Id, cancellationToken)) allowed.Add(org); return allowed;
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

    public async Task<Ticketing.Core.Contracts.OrganizationMembershipSnapshot?> GetSnapshotAsync(Guid orgId, Guid userId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT m.org_id,m.user_id,m.status,m.membership_generation,m.suspended_at FROM organization_members m JOIN organizations o ON o.id=m.org_id WHERE m.org_id=@org AND m.user_id=@user AND o.status='active'", c);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("user", userId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadSnapshot(reader) : null;
    }

    public async Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT m.org_id,m.user_id,m.status,m.membership_generation,m.suspended_at FROM organization_members m JOIN organizations o ON o.id=m.org_id WHERE m.user_id=@user AND m.status <> 'left' AND o.status='active'", c);
        cmd.Parameters.AddWithValue("user", userId);
        var result = new List<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadSnapshot(reader));
        return result;
    }

    public async Task<IReadOnlyList<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>> ListSnapshotsAsync(Guid orgId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return [];
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, cancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT m.org_id,m.user_id,m.status,m.membership_generation,m.suspended_at FROM organization_members m JOIN organizations o ON o.id=m.org_id WHERE m.org_id=@org AND m.user_id = ANY(@users) AND o.status='active'", c);
        cmd.Parameters.AddWithValue("org", orgId);
        cmd.Parameters.AddWithValue("users", userIds.Distinct().ToArray());
        var result = new List<Ticketing.Core.Contracts.OrganizationMembershipSnapshot>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(ReadSnapshot(reader));
        return result;
    }

    private static Ticketing.Core.Contracts.OrganizationMembershipSnapshot ReadSnapshot(NpgsqlDataReader r)
        => new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt32(3), r.IsDBNull(4) ? null : RbacGuard.Utc(r.GetDateTime(4)));

    private static async Task EnsureUserAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct) { await using var cmd = new NpgsqlCommand("SELECT 1 FROM users WHERE id=@id", c, tx); cmd.Parameters.AddWithValue("id", id); if (await cmd.ExecuteScalarAsync(ct) is null) throw new NotFoundException(BusinessErrorCodes.UserNotFound); }
    private async Task RemoveOrganizationAssignmentsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid orgId, Guid userId, Guid actorId, CancellationToken ct)
    {
        if (audit is null)
        {
            await using var removeRoles = new NpgsqlCommand("DELETE FROM user_roles WHERE user_id=@user AND org_id=@org", c, tx);
            removeRoles.Parameters.AddWithValue("user", userId); removeRoles.Parameters.AddWithValue("org", orgId);
            await removeRoles.ExecuteNonQueryAsync(ct);
            await using var removePermissions = new NpgsqlCommand("DELETE FROM user_permissions WHERE user_id=@user AND org_id=@org", c, tx);
            removePermissions.Parameters.AddWithValue("user", userId); removePermissions.Parameters.AddWithValue("org", orgId);
            await removePermissions.ExecuteNonQueryAsync(ct);
            return;
        }

        var roleIds = new List<Guid>();
        await using (var removeRoles = new NpgsqlCommand("DELETE FROM user_roles WHERE user_id=@user AND org_id=@org RETURNING role_id", c, tx))
        {
            removeRoles.Parameters.AddWithValue("user", userId); removeRoles.Parameters.AddWithValue("org", orgId);
            await using var reader = await removeRoles.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) roleIds.Add(reader.GetGuid(0));
        }
        foreach (var roleId in roleIds)
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorId, "role.remove", userId,
                AuditLog.Metadata(("roleId", roleId), ("orgId", orgId), ("reason", "membership.left"))), c, tx, ct);

        var permissions = new List<(Guid Id, string Effect)>();
        await using (var removePermissions = new NpgsqlCommand("DELETE FROM user_permissions WHERE user_id=@user AND org_id=@org RETURNING permission_id,effect", c, tx))
        {
            removePermissions.Parameters.AddWithValue("user", userId); removePermissions.Parameters.AddWithValue("org", orgId);
            await using var reader = await removePermissions.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) permissions.Add((reader.GetGuid(0), reader.GetString(1)));
        }
        foreach (var (permissionId, effect) in permissions)
            await audit.WriteInTransactionAsync(AuditLogEntry.ForUser(actorId, "permission.remove", userId,
                AuditLog.Metadata(("permissionId", permissionId), ("orgId", orgId), ("effect", effect), ("reason", "membership.left"))), c, tx, ct);
    }
    private static async Task EnsureMembershipExistsAsync(NpgsqlConnection c, Guid org, Guid user, CancellationToken ct) { await using var cmd = new NpgsqlCommand("SELECT 1 FROM organization_members WHERE org_id=@org AND user_id=@user", c); cmd.Parameters.AddWithValue("org", org); cmd.Parameters.AddWithValue("user", user); if (await cmd.ExecuteScalarAsync(ct) is null) throw new NotFoundException(BusinessErrorCodes.NotFound, "Membership not found."); }
    private static void ValidateStatus(string status) { if (status is not ("active" or "suspended" or "left")) throw new ValidationException(BusinessErrorCodes.ValidationError, "Status must be active, suspended or left."); }
    private static async Task<List<OrganizationMemberDto>> ReadManyAsync(NpgsqlCommand cmd, CancellationToken ct) { var result = new List<OrganizationMemberDto>(); await using var r = await cmd.ExecuteReaderAsync(ct); while (await r.ReadAsync(ct)) result.Add(Read(r)); return result; }
    private static OrganizationMemberDto Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), RbacGuard.Utc(r.GetDateTime(6)), RbacGuard.Utc(r.GetDateTime(7)), r.GetInt32(8));
}

/// <summary>Tin outbox khi thành viên BTC chuyển sang <c>left</c>; Catalog kết thúc phân công nội bộ.</summary>
internal static class OrganizationMemberLeftOutbox
{
    public const string AggregateType = "organization_member";

    public static Ticketing.Core.Contracts.IntegrationEvents.OrganizationMemberLeftIntegrationEvent Payload(
        Guid orgId, Guid userId, int generation, Guid actorUserId) =>
        new(orgId, userId, generation, actorUserId, DateTimeOffset.UtcNow);
}
