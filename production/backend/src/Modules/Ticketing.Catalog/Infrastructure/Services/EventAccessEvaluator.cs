using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Tính quyền cấp sự kiện theo thứ tự của kế hoạch nhân sự sự kiện:
/// <list type="number">
/// <item>Sự kiện và tổ chức sở hữu lấy từ dữ liệu; không có sự kiện thì không có quyền.</item>
/// <item>Nguồn tổ chức: thành viên BTC <c>active</c> có quyền tổ chức mới (đã áp <c>deny</c>).</item>
/// <item>Nguồn người tạo: <c>OrganizerId</c> là người dùng, thành viên BTC <c>active</c>, có quyền
/// tổ chức cũ tương ứng (đã áp <c>deny</c>).</item>
/// <item>Nguồn nhân sự: bản ghi chưa thu hồi, chưa hết hạn; nội bộ thì đúng lần tham gia BTC và
/// thành viên đang <c>active</c>.</item>
/// </list>
/// Flag <see cref="FeatureNames.EventMembershipV1"/> tắt thì chỉ còn nguồn người tạo.
/// Không cache: thu hồi phải có hiệu lực ở request kế tiếp.
/// </summary>
public sealed class EventAccessEvaluator(
    CatalogDbContext db,
    IOrganizationStaffDirectory memberships,
    IAuthorizationDecisionService decisions,
    IFeatureFlags features,
    TimeProvider? timeProvider = null) : IEventAccessEvaluator
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public Task<Guid?> GetVenueIdAsync(Guid eventId, CancellationToken cancellationToken = default) =>
        db.Events.AsNoTracking().Where(e => e.Id == eventId).Select(e => e.VenueId).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken cancellationToken = default)
    {
        if (!EventPermissions.IsKnown(eventPermission)) return false;
        var access = await GetAccessAsync(userId, eventId, cancellationToken);
        return access?.Has(eventPermission) == true;
    }

    public async Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken cancellationToken = default) =>
        (await GetAccessManyAsync(userId, [eventId], cancellationToken)).FirstOrDefault();

    /// <summary>
    /// Như <see cref="GetAccessAsync"/> cho nhiều sự kiện, với số truy vấn không tăng theo số sự
    /// kiện: một lượt đọc sự kiện, một lượt đọc bản ghi nhân sự, mỗi tổ chức một lượt hỏi tư cách
    /// thành viên và quyền. Bỏ qua sự kiện không tồn tại hoặc không có quyền nào; giữ thứ tự đầu vào.
    /// </summary>
    public async Task<IReadOnlyList<EventAccessDto>> GetAccessManyAsync(
        Guid userId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken = default)
    {
        if (eventIds.Count == 0) return [];
        var ids = eventIds.Distinct().ToArray();
        var events = (await db.Events.AsNoTracking()
            .Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.OrganizationId, e.OrganizerId, e.Title })
            .ToListAsync(cancellationToken)).ToDictionary(e => e.Id);
        if (events.Count == 0) return [];

        var enabled = features.IsEnabled(FeatureNames.EventMembershipV1);
        var now = _time.GetUtcNow().UtcDateTime;
        var members = enabled
            ? (await db.EventMembers.AsNoTracking().Include(m => m.Roles)
                .Where(m => ids.Contains(m.EventId) && m.UserId == userId && m.RevokedAt == null)
                .ToListAsync(cancellationToken)).ToDictionary(m => m.EventId)
            : [];

        var organizations = new Dictionary<Guid, (OrganizationMembershipSnapshot? Membership, IReadOnlyDictionary<string, IReadOnlyList<string>>? Effects)>();
        var result = new List<EventAccessDto>(events.Count);
        foreach (var eventId in ids)
        {
            if (!events.TryGetValue(eventId, out var ev)) continue;
            if (!organizations.TryGetValue(ev.OrganizationId, out var organization))
            {
                var snapshot = await memberships.GetMembershipAsync(ev.OrganizationId, userId, cancellationToken);
                var effects = snapshot?.IsActive == true
                    ? await decisions.CollectPermissionEffectsAsync(userId, ev.OrganizationId, cancellationToken)
                    : null;
                organizations[ev.OrganizationId] = organization = (snapshot, effects);
            }
            members.TryGetValue(eventId, out var member);
            var dto = Compute(ev.Id, ev.OrganizationId, ev.OrganizerId, ev.Title, userId,
                organization.Membership, organization.Effects, member, enabled, now);
            if (dto is not null) result.Add(dto);
        }
        return result;
    }

    private static EventAccessDto? Compute(
        Guid eventId, Guid organizationId, Guid organizerId, string title, Guid userId,
        OrganizationMembershipSnapshot? membership, IReadOnlyDictionary<string, IReadOnlyList<string>>? effects,
        EventMember? member, bool enabled, DateTime now)
    {
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        var sources = new List<string>();

        if (membership?.IsActive == true && effects is not null)
        {
            if (enabled)
            {
                if (Allowed(effects, EventPermissionMatrix.OrganizationEventsManagePermission))
                {
                    permissions.UnionWith(EventPermissionMatrix.OrganizationManagerPermissions);
                    sources.Add(EventAccessSources.Organization);
                }
                if (Allowed(effects, EventPermissionMatrix.OrganizationEventStaffManagePermission))
                {
                    permissions.Add(EventPermissions.StaffManage);
                    if (!sources.Contains(EventAccessSources.Organization)) sources.Add(EventAccessSources.Organization);
                }
            }

            if (organizerId == userId)
            {
                var creatorAny = false;
                foreach (var (eventPermission, legacy) in EventPermissionMatrix.CreatorLegacyPermission)
                {
                    if (!Allowed(effects, legacy)) continue;
                    permissions.Add(eventPermission);
                    creatorAny = true;
                }
                if (creatorAny) sources.Add(EventAccessSources.Creator);
            }
        }

        var suspended = false;
        if (!enabled) member = null;
        if (member is not null && !member.IsExpired(now))
        {
            var valid = member.Source == EventMemberSources.External
                || membership?.IsActiveGeneration(member.OrganizationMembershipGeneration) == true;
            suspended = member.Source == EventMemberSources.Internal
                && membership is { Status: "suspended" }
                && membership.Generation == member.OrganizationMembershipGeneration;
            if (valid)
            {
                permissions.UnionWith(EventPermissionMatrix.PermissionsForRoles(member.RoleCodes));
                sources.Add(EventAccessSources.EventMember);
            }
        }

        // Không còn quyền nào thì coi như không có quyền (404 ở /access), kể cả khi còn bản ghi
        // nhân sự quá hạn hoặc thuộc lần tham gia BTC trước. Riêng thành viên đang tạm ngưng vẫn
        // nhận kết quả rỗng có cờ membershipSuspended để giao diện giải thích.
        if (permissions.Count == 0 && !suspended) return null;

        return new EventAccessDto(
            eventId,
            organizationId,
            title,
            sources,
            member?.RoleCodes ?? [],
            EventPermissions.All.Where(permissions.Contains).ToArray(),
            member?.Id,
            member?.Source,
            member?.ExpiresAt,
            suspended);
    }

    public async Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
        Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default)
    {
        if (!EventPermissions.IsKnown(eventPermission)) return [];
        var enabled = features.IsEnabled(FeatureNames.EventMembershipV1);
        var now = _time.GetUtcNow().UtcDateTime;
        var result = new HashSet<Guid>();

        var active = (await memberships.ListMembershipsForUserAsync(userId, cancellationToken))
            .Where(m => organizationId is null || m.OrganizationId == organizationId)
            .ToArray();

        var manageAllOrgs = new List<Guid>();
        var creatorOrgs = new List<Guid>();
        foreach (var membership in active.Where(m => m.IsActive))
        {
            var effects = await decisions.CollectPermissionEffectsAsync(userId, membership.OrganizationId, cancellationToken);
            var viaOrganization = enabled && (eventPermission == EventPermissions.StaffManage
                ? Allowed(effects, EventPermissionMatrix.OrganizationEventStaffManagePermission)
                : EventPermissionMatrix.OrganizationManagerPermissions.Contains(eventPermission)
                  && Allowed(effects, EventPermissionMatrix.OrganizationEventsManagePermission));
            if (viaOrganization) manageAllOrgs.Add(membership.OrganizationId);
            else if (EventPermissionMatrix.CreatorLegacyPermission.TryGetValue(eventPermission, out var legacy) && Allowed(effects, legacy))
                creatorOrgs.Add(membership.OrganizationId);
        }

        if (manageAllOrgs.Count > 0)
            result.UnionWith(await db.Events.AsNoTracking()
                .Where(e => manageAllOrgs.Contains(e.OrganizationId)).Select(e => e.Id).ToListAsync(cancellationToken));
        if (creatorOrgs.Count > 0)
            result.UnionWith(await db.Events.AsNoTracking()
                .Where(e => e.OrganizerId == userId && creatorOrgs.Contains(e.OrganizationId)).Select(e => e.Id).ToListAsync(cancellationToken));

        if (enabled)
        {
            var roles = EventPermissionMatrix.RolePermissions
                .Where(pair => pair.Value.Contains(eventPermission)).Select(pair => pair.Key).ToArray();
            if (roles.Length > 0)
            {
                var candidates = await db.EventMembers.AsNoTracking()
                    .Where(m => m.UserId == userId && m.RevokedAt == null && (m.ExpiresAt == null || m.ExpiresAt > now)
                                && m.Roles.Any(r => roles.Contains(r.RoleCode)))
                    .Select(m => new { m.EventId, m.Source, m.OrganizationMembershipGeneration, m.Event.OrganizationId })
                    .ToListAsync(cancellationToken);
                var byOrg = active.ToDictionary(m => m.OrganizationId);
                foreach (var candidate in candidates)
                {
                    if (organizationId is not null && candidate.OrganizationId != organizationId) continue;
                    var valid = candidate.Source == EventMemberSources.External
                        || (byOrg.TryGetValue(candidate.OrganizationId, out var m) && m.IsActiveGeneration(candidate.OrganizationMembershipGeneration));
                    if (valid) result.Add(candidate.EventId);
                }
            }
        }

        return result;
    }

    private static bool Allowed(IReadOnlyDictionary<string, IReadOnlyList<string>> effects, string key) =>
        effects.TryGetValue(key, out var list)
        && list.Contains("allow", StringComparer.Ordinal)
        && !list.Contains("deny", StringComparer.Ordinal);
}
