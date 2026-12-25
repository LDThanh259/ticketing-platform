using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.EventMembers;

/// <summary>Trạng thái hiển thị của một bản ghi nhân sự.</summary>
public static class EventMemberStatuses
{
    public const string Active = "active";
    /// <summary>Thành viên BTC đang tạm ngưng: quyền bị khóa nhưng bản ghi vẫn giữ.</summary>
    public const string Suspended = "suspended";
    public const string Expired = "expired";
    /// <summary>Thành viên BTC đã rời hoặc đã quay lại ở lần tham gia khác.</summary>
    public const string Inactive = "inactive";
}

public sealed record EventMemberDto(
    Guid Id,
    Guid EventId,
    Guid UserId,
    string? Email,
    string? DisplayName,
    string Source,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    string Status,
    DateTime JoinedAt,
    DateTime? ExpiresAt,
    Guid AssignedBy,
    int RowVersion);

/// <summary>Chủ và quản trị BTC: quyền kế thừa, không phải bản ghi để thu hồi.</summary>
public sealed record InheritedEventManagerDto(Guid UserId, string? Email, string? DisplayName);

public sealed record EventMemberListDto(
    IReadOnlyList<EventMemberDto> Members,
    IReadOnlyList<InheritedEventManagerDto> InheritedManagers);

public sealed record EventMemberCandidateDto(Guid UserId, string? Email, string? DisplayName);

public sealed record AssignEventMemberRequest(Guid UserId, IReadOnlyList<string> Roles, DateTime? ExpiresAt);

public sealed record UpdateEventMemberRequest(IReadOnlyList<string>? Roles, DateTime? ExpiresAt, bool ClearExpiry, int RowVersion);

/// <param name="RevokedAt">Null khi chỉ xem trước (<c>dryRun</c>).</param>
/// <param name="AffectedShifts">Số ca trực còn hiệu lực của người này trên sự kiện, sẽ bị Admission thu hồi.</param>
public sealed record RevokeEventMemberResult(Guid EventMemberId, DateTime? RevokedAt, int AffectedShifts);

/// <summary>
/// Vòng đời nhân sự sự kiện nội bộ: phân công, đổi vai trò và hạn, thu hồi. Mỗi thay đổi ghi
/// audit và outbox cùng giao dịch với dữ liệu. Người gọi phải đã kiểm
/// <see cref="EventPermissions.StaffManage"/>; service chỉ kiểm điều kiện nghiệp vụ.
/// </summary>
public sealed class EventMembershipService(
    CatalogDbContext db,
    IOrganizationStaffDirectory organizations,
    IAuthorizationDecisionService decisions,
    IOutboxRepository outbox,
    IAuditLogWriter audit,
    TimeProvider? timeProvider = null,
    ICheckInShiftDirectory? shifts = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<EventMemberListDto> ListAsync(Guid eventId, CancellationToken ct)
    {
        var organizationId = await OrganizationOfAsync(eventId, ct);
        var now = Now;
        var rows = await db.EventMembers.AsNoTracking().Include(m => m.Roles)
            .Where(m => m.EventId == eventId && m.RevokedAt == null)
            .ToListAsync(ct);
        // Hồ sơ gồm cả người đang tạm ngưng: trạng thái suspended vẫn kèm tên và email.
        var profiles = await organizations.GetProfilesAsync(organizationId, rows.Select(r => r.UserId).ToArray(), ct);
        var snapshots = await organizations.GetMembershipsAsync(organizationId,
            rows.Where(r => r.Source == EventMemberSources.Internal).Select(r => r.UserId).ToArray(), ct);

        var members = new List<EventMemberDto>();
        foreach (var row in rows)
        {
            var snapshot = row.Source == EventMemberSources.Internal
                ? snapshots.GetValueOrDefault(row.UserId)
                : null;
            profiles.TryGetValue(row.UserId, out var profile);
            members.Add(ToDto(row, StatusOf(row, snapshot, now), profile));
        }

        var managers = await organizations.ListActiveWithPermissionAsync(
            organizationId, EventPermissionMatrix.OrganizationEventsManagePermission, ct);
        if (managers is null)
        {
            var found = new List<OrganizationStaffMember>();
            foreach (var person in await organizations.ListActiveAsync(organizationId, ct))
            {
                var effects = await decisions.CollectPermissionEffectsAsync(person.UserId, organizationId, ct);
                if (Allowed(effects, EventPermissionMatrix.OrganizationEventsManagePermission)) found.Add(person);
            }
            managers = found;
        }
        var inherited = managers.Select(p => new InheritedEventManagerDto(p.UserId, p.Email, p.DisplayName)).ToList();

        return new EventMemberListDto(
            members.OrderBy(m => m.DisplayName ?? m.Email, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            inherited.OrderBy(m => m.DisplayName ?? m.Email, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    /// <summary>
    /// Thành viên BTC đang hoạt động chưa có quyền còn hiệu lực trên sự kiện. Cùng điều kiện với
    /// <see cref="AssignInternalAsync"/>: bản ghi quá hạn hoặc thuộc lần tham gia BTC trước không
    /// chặn phân công lại, nên người đó vẫn là ứng viên.
    /// </summary>
    public async Task<IReadOnlyList<EventMemberCandidateDto>> ListCandidatesAsync(Guid eventId, CancellationToken ct)
    {
        var organizationId = await OrganizationOfAsync(eventId, ct);
        var now = Now;
        var open = await db.EventMembers.AsNoTracking()
            .Where(m => m.EventId == eventId && m.RevokedAt == null && (m.ExpiresAt == null || m.ExpiresAt > now))
            .Select(m => new { m.UserId, m.Source, m.OrganizationMembershipGeneration })
            .ToListAsync(ct);
        var snapshots = await organizations.GetMembershipsAsync(organizationId,
            open.Where(r => r.Source == EventMemberSources.Internal).Select(r => r.UserId).ToArray(), ct);
        var taken = open
            .Where(row => row.Source == EventMemberSources.External
                || snapshots.GetValueOrDefault(row.UserId)?.IsActiveGeneration(row.OrganizationMembershipGeneration) == true)
            .Select(row => row.UserId)
            .ToHashSet();
        return (await organizations.ListActiveAsync(organizationId, ct))
            .Where(p => !taken.Contains(p.UserId))
            .Select(p => new EventMemberCandidateDto(p.UserId, p.Email, p.DisplayName))
            .OrderBy(p => p.DisplayName ?? p.Email, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public async Task<EventMemberDto> AssignInternalAsync(Guid eventId, AssignEventMemberRequest request, Guid actorId, CancellationToken ct)
    {
        var roles = ValidateRoles(request.Roles);
        var now = Now;
        var expiresAt = ValidateExpiry(request.ExpiresAt, now);
        var organizationId = await OrganizationOfAsync(eventId, ct);
        var membership = await organizations.GetMembershipAsync(organizationId, request.UserId, ct);
        if (membership?.IsActive != true)
            throw new ValidationException(BusinessErrorCodes.EventMemberNotEligible,
                "Only active members of the organizing organization can be assigned.");

        EventMember? created = null;
        await InTransactionAsync(async (connection, transaction) =>
        {
            var existing = await db.EventMembers.Include(m => m.Roles)
                .FirstOrDefaultAsync(m => m.EventId == eventId && m.UserId == request.UserId && m.RevokedAt == null, ct);
            var replaced = (Guid?)null;
            if (existing is not null)
            {
                var stillValid = !existing.IsExpired(now)
                    && (existing.Source == EventMemberSources.External || membership.IsActiveGeneration(existing.OrganizationMembershipGeneration));
                if (stillValid)
                    throw new ConflictException(BusinessErrorCodes.EventMemberAlreadyAssigned,
                        "This person already has active access to the event.");
                // Bản ghi cũ quá hạn hoặc thuộc lần tham gia BTC trước: kết thúc trước khi cấp mới.
                // Quá hạn thì kết thúc tại hạn đã đặt như CloseExpiredAsync, không phải lúc phân công
                // lại: lượt quét offline giữa hai mốc đó vẫn phải bị từ chối.
                var expired = existing.IsExpired(now);
                var endedAt = expired ? existing.ExpiresAt!.Value : now;
                existing.Revoke(expired ? EventMemberRevokeReasons.Expired : EventMemberRevokeReasons.Replaced, actorId, endedAt);
                // Worker hết hạn có thể vừa đóng cùng bản ghi: 409 để người dùng tải lại, không 500.
                await SaveWithConcurrencyAsync(ct);
                replaced = existing.Id;
                await WriteScannerChangeAsync(existing, false, null, existing.RevokeReason!, endedAt, connection, transaction, ct);
            }

            created = EventMember.CreateInternal(eventId, request.UserId, membership.Generation, roles, expiresAt, actorId, now);
            db.EventMembers.Add(created);
            await db.SaveChangesAsync(ct);
            await WriteAuditAsync(actorId, "event.member.assign", created, connection, transaction, ct,
                ("roles", string.Join(',', created.RoleCodes)), ("expiresAt", expiresAt), ("replaced", replaced));
        }, ct);

        var profile = await ProfileAsync(organizationId, request.UserId, ct);
        return ToDto(created!, EventMemberStatuses.Active, profile);
    }

    public async Task<EventMemberDto> UpdateAsync(Guid eventId, Guid memberId, UpdateEventMemberRequest request, Guid actorId, CancellationToken ct)
    {
        var now = Now;
        var roles = request.Roles is null ? null : ValidateRoles(request.Roles);
        var expiresAt = request.ClearExpiry ? null : ValidateExpiry(request.ExpiresAt, now);
        var organizationId = await OrganizationOfAsync(eventId, ct);

        EventMember? member = null;
        await InTransactionAsync(async (connection, transaction) =>
        {
            member = await LoadForWriteAsync(eventId, memberId, request.RowVersion, ct);
            // Quá hạn là đã kết thúc, dù worker chưa kịp đóng: sửa hạn ở đây sẽ làm bản ghi sống
            // lại và xóa ranh giới giữa hai lần phân công. Muốn tiếp tục thì phân công lại.
            if (member.IsExpired(now))
                throw new ConflictException(BusinessErrorCodes.EventMemberExpired,
                    "This event staff access has expired. Assign the person again instead.");
            var hadScanner = member.RoleCodes.Contains(EventRoleCodes.Scanner);
            var expiryChanged = request.ClearExpiry || (request.ExpiresAt is not null && request.ExpiresAt != member.ExpiresAt);
            var nextExpiry = expiryChanged ? expiresAt : member.ExpiresAt;

            if (hadScanner && roles is not null && !roles.Contains(EventRoleCodes.Scanner))
            {
                // Gỡ soát vé: đóng bản ghi hiện tại (giữ vai trò làm lịch sử) và mở bản ghi mới.
                var previous = member;
                var removedRoles = previous.RoleCodes.Except(roles, StringComparer.Ordinal).ToArray();
                member = previous.Succeed(roles, nextExpiry, actorId, now);
                await SaveWithConcurrencyAsync(ct);
                db.EventMembers.Add(member);
                await db.SaveChangesAsync(ct);
                await WriteScannerChangeAsync(previous, false, null, EventMemberRevokeReasons.RoleRemoved, now, connection, transaction, ct);
                await WriteAuditAsync(actorId, "event.member.update", member, connection, transaction, ct,
                    ("roles", string.Join(',', member.RoleCodes)), ("removedRoles", string.Join(',', removedRoles)),
                    ("expiresAt", member.ExpiresAt), ("replaced", previous.Id));
                return;
            }

            var removed = roles is null ? [] : member.ReplaceRoles(roles, actorId, now);
            if (expiryChanged) member.SetExpiry(expiresAt, now);
            else member.Touch(now);
            await SaveWithConcurrencyAsync(ct);

            if (hadScanner && expiryChanged)
                await WriteScannerChangeAsync(member, true, member.ExpiresAt, "expiry_changed", now, connection, transaction, ct);

            await WriteAuditAsync(actorId, "event.member.update", member, connection, transaction, ct,
                ("roles", string.Join(',', member.RoleCodes)), ("removedRoles", string.Join(',', removed)),
                ("expiresAt", member.ExpiresAt));
        }, ct);

        var snapshot = member!.Source == EventMemberSources.Internal
            ? await organizations.GetMembershipAsync(organizationId, member.UserId, ct)
            : null;
        return ToDto(member, StatusOf(member, snapshot, now), await ProfileAsync(organizationId, member.UserId, ct));
    }

    public async Task<RevokeEventMemberResult> RevokeAsync(Guid eventId, Guid memberId, int rowVersion, Guid actorId, CancellationToken ct, bool dryRun = false)
    {
        var now = Now;
        await OrganizationOfAsync(eventId, ct);
        if (dryRun)
        {
            var preview = await db.EventMembers.AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId && m.EventId == eventId && m.RevokedAt == null, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.EventMemberNotFound, "Event staff member not found.");
            return new RevokeEventMemberResult(preview.Id, null, await CountShiftsAsync(preview.Id, now, ct));
        }

        // Đếm trước khi thu hồi, theo đúng bản ghi này: đó là các ca sẽ bị Admission thu hồi.
        var affected = await CountShiftsAsync(memberId, now, ct);
        EventMember? member = null;
        await InTransactionAsync(async (connection, transaction) =>
        {
            member = await LoadForWriteAsync(eventId, memberId, rowVersion, ct);
            member.Revoke(EventMemberRevokeReasons.Manual, actorId, now);
            await SaveWithConcurrencyAsync(ct);
            await WriteScannerChangeAsync(member, false, null, EventMemberRevokeReasons.Manual, now, connection, transaction, ct);
            await WriteAuditAsync(actorId, "event.member.revoke", member, connection, transaction, ct,
                ("roles", string.Join(',', member.RoleCodes)));
        }, ct);
        return new RevokeEventMemberResult(member!.Id, now, affected);
    }

    /// <summary>
    /// Kết thúc mọi phân công nội bộ của một người ở các sự kiện của tổ chức khi họ rời BTC.
    /// Idempotent: chạy lại không ghi thêm gì.
    /// </summary>
    /// <param name="generation">Lần tham gia đã kết thúc. Bản ghi của lần tham gia sau (người đã
    /// quay lại trước khi tin này được xử lý) không bị đụng tới.</param>
    public async Task<int> RevokeForOrganizationLeftAsync(Guid organizationId, Guid userId, int generation, DateTimeOffset occurredAt, CancellationToken ct)
    {
        var revokedAt = occurredAt.UtcDateTime;
        var count = 0;
        await InTransactionAsync(async (connection, transaction) =>
        {
            // Gồm cả bản ghi của lần tham gia đó đã kết thúc muộn hơn lúc rời (người rời rồi quay lại
            // và được phân công lại trước khi tin này được xử lý): lịch sử phải giữ mốc rời thật.
            var rows = await db.EventMembers.Include(m => m.Roles)
                .Where(m => m.UserId == userId && m.Source == EventMemberSources.Internal
                            && (m.RevokedAt == null || m.RevokedAt > revokedAt)
                            && m.OrganizationMembershipGeneration <= generation
                            && m.Event.OrganizationId == organizationId)
                .ToListAsync(ct);
            var now = Now;
            count = 0;
            foreach (var row in rows)
            {
                if (row.RevokedAt is null)
                    row.Revoke(EventMemberRevokeReasons.OrganizationLeft, null, revokedAt);
                else if (!row.EndNoLaterThan(revokedAt, now))
                    continue;
                await WriteScannerChangeAsync(row, false, null, EventMemberRevokeReasons.OrganizationLeft, revokedAt, connection, transaction, ct);
                await WriteAuditAsync(null, "event.member.revoke", row, connection, transaction, ct,
                    ("reason", EventMemberRevokeReasons.OrganizationLeft));
                count++;
            }
            await SaveWithConcurrencyAsync(ct);
        }, ct);
        return count;
    }

    /// <summary>Ghi <c>revoke_reason = expired</c> cho các bản ghi đã quá hạn để dữ liệu nhất quán.</summary>
    public async Task<int> CloseExpiredAsync(int batchSize, CancellationToken ct)
    {
        var now = Now;
        var count = 0;
        await InTransactionAsync(async (connection, transaction) =>
        {
            var rows = await db.EventMembers.Include(m => m.Roles)
                .Where(m => m.RevokedAt == null && m.ExpiresAt != null && m.ExpiresAt <= now)
                .OrderBy(m => m.ExpiresAt).Take(batchSize)
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                // Thời điểm kết thúc là hạn đã đặt, không phải lúc job chạy: lượt quét offline giữa
                // hai mốc đó vẫn phải bị từ chối.
                row.Revoke(EventMemberRevokeReasons.Expired, null, row.ExpiresAt!.Value);
                await WriteScannerChangeAsync(row, false, null, EventMemberRevokeReasons.Expired, row.ExpiresAt!.Value, connection, transaction, ct);
            }
            await db.SaveChangesAsync(ct);
            count = rows.Count;
        }, ct);
        return count;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private Task<int> CountShiftsAsync(Guid eventMemberId, DateTime now, CancellationToken ct) =>
        shifts is null ? Task.FromResult(0) : shifts.CountActiveAsync(eventMemberId, now, ct);

    private async Task<Guid> OrganizationOfAsync(Guid eventId, CancellationToken ct) =>
        await db.Events.AsNoTracking().Where(e => e.Id == eventId).Select(e => (Guid?)e.OrganizationId).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, "Event not found.");

    private async Task<EventMember> LoadForWriteAsync(Guid eventId, Guid memberId, int rowVersion, CancellationToken ct)
    {
        var member = await db.EventMembers.Include(m => m.Roles)
            .FirstOrDefaultAsync(m => m.Id == memberId && m.EventId == eventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventMemberNotFound, "Event staff member not found.");
        // Bản ghi vừa bị thay (gỡ soát vé tạo bản ghi mới) hoặc thu hồi bởi người khác: người đang
        // sửa bằng phiên bản cũ nhận 409 như mọi cập nhật đồng thời, không phải 404. Bản ghi đã kết
        // thúc mà phiên bản khớp (người gọi biết nó đã kết thúc) thì vẫn là 404.
        if (member.RevokedAt is not null)
            throw member.RowVersion != rowVersion
                ? new ConflictException(BusinessErrorCodes.EventMemberVersionConflict, "Event staff member was modified by another request.")
                : new NotFoundException(BusinessErrorCodes.EventMemberNotFound, "Event staff member not found.");
        if (member.RowVersion != rowVersion)
            throw new ConflictException(BusinessErrorCodes.EventMemberVersionConflict, "Event staff member was modified by another request.");
        return member;
    }

    private async Task SaveWithConcurrencyAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(BusinessErrorCodes.EventMemberVersionConflict, "Event staff member was modified by another request.");
        }
    }

    /// <summary>
    /// Chạy trong một giao dịch; Postgres thì đưa connection/transaction để outbox và audit cùng
    /// commit. InMemory (dev/test) ghi outbox và audit không giao dịch.
    /// </summary>
    private async Task InTransactionAsync(Func<NpgsqlConnection?, NpgsqlTransaction?, Task> work, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            await work(null, null);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await work((NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction());
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw new ConflictException(BusinessErrorCodes.EventMemberAlreadyAssigned, "This person already has active access to the event.");
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private Task WriteScannerChangeAsync(
        EventMember member, bool scannerActive, DateTime? validUntil, string reason, DateTime occurredAt,
        NpgsqlConnection? connection, NpgsqlTransaction? transaction, CancellationToken ct)
    {
        if (!member.RoleCodes.Contains(EventRoleCodes.Scanner) && reason != EventMemberRevokeReasons.RoleRemoved)
            return Task.CompletedTask;
        var payload = new EventMemberScannerAccessChangedIntegrationEvent(
            member.Id, member.EventId, member.UserId, scannerActive, validUntil, reason,
            new DateTimeOffset(DateTime.SpecifyKind(occurredAt, DateTimeKind.Utc)));
        return connection is null
            ? outbox.WriteAsync("event_member", member.Id.ToString(), EventMembershipEventTypes.ScannerAccessChanged, payload, ct)
            : outbox.WriteAsync("event_member", member.Id.ToString(), EventMembershipEventTypes.ScannerAccessChanged, payload, connection, transaction, ct);
    }

    private Task WriteAuditAsync(
        Guid? actorId, string action, EventMember member, NpgsqlConnection? connection, NpgsqlTransaction? transaction,
        CancellationToken ct, params (string Key, object? Value)[] extra)
    {
        var metadata = new (string Key, object? Value)[]
        {
            ("eventId", member.EventId), ("userId", member.UserId), ("source", member.Source)
        }.Concat(extra).ToArray();
        var entry = new AuditLogEntry(Guid.NewGuid(), actorId, action, "event_member", member.Id.ToString(),
            AuditMetadata.From(metadata), null, null, _time.GetUtcNow());
        return connection is null || transaction is null
            ? audit.WriteAsync(entry, ct)
            : audit.WriteInTransactionAsync(entry, connection, transaction, ct);
    }

    // Cùng nguồn với ListAsync: gồm cả người đang tạm ngưng.
    private async Task<OrganizationStaffMember?> ProfileAsync(Guid organizationId, Guid userId, CancellationToken ct) =>
        (await organizations.GetProfilesAsync(organizationId, [userId], ct)).GetValueOrDefault(userId);

    private static string StatusOf(EventMember member, OrganizationMembershipSnapshot? snapshot, DateTime now)
    {
        if (member.IsExpired(now)) return EventMemberStatuses.Expired;
        if (member.Source == EventMemberSources.External) return EventMemberStatuses.Active;
        if (snapshot is null || snapshot.Generation != member.OrganizationMembershipGeneration || snapshot.Status == "left")
            return EventMemberStatuses.Inactive;
        return snapshot.Status == "suspended" ? EventMemberStatuses.Suspended : EventMemberStatuses.Active;
    }

    private static EventMemberDto ToDto(EventMember member, string status, OrganizationStaffMember? profile) =>
        new(member.Id, member.EventId, member.UserId, profile?.Email, profile?.DisplayName, member.Source,
            member.RoleCodes,
            status == EventMemberStatuses.Active
                ? EventPermissions.All.Where(EventPermissionMatrix.PermissionsForRoles(member.RoleCodes).Contains).ToArray()
                : [],
            status, member.JoinedAt, member.ExpiresAt, member.AssignedBy, member.RowVersion);

    private static string[] ValidateRoles(IReadOnlyList<string>? roles)
    {
        var requested = (roles ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (requested.Length == 0)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "At least one role is required.",
                new Dictionary<string, string[]> { ["roles"] = ["At least one role is required."] });
        var unavailable = requested.Where(r => !EventRoleCodes.IsAssignable(r)).ToArray();
        if (unavailable.Length > 0)
            throw new ValidationException(BusinessErrorCodes.EventRoleNotAvailable, "This event role is not available.",
                new Dictionary<string, string[]> { ["roles"] = unavailable });
        return requested;
    }

    private static DateTime? ValidateExpiry(DateTime? expiresAt, DateTime now)
    {
        if (expiresAt is null) return null;
        var utc = expiresAt.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(expiresAt.Value, DateTimeKind.Utc)
            : expiresAt.Value.ToUniversalTime();
        if (utc <= now)
            throw new ValidationException(BusinessErrorCodes.EventMemberExpiryInvalid, "Access expiry must be in the future.",
                new Dictionary<string, string[]> { ["expiresAt"] = ["Access expiry must be in the future."] });
        return utc;
    }

    private static bool Allowed(IReadOnlyDictionary<string, IReadOnlyList<string>> effects, string key) =>
        effects.TryGetValue(key, out var list)
        && list.Contains("allow", StringComparer.Ordinal)
        && !list.Contains("deny", StringComparer.Ordinal);
}
