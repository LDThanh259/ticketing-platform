using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Catalog.Infrastructure.Services;

/// <summary>
/// Implementation của <see cref="IEventStaffDirectory"/>. Xét theo thời điểm truyền vào thay vì
/// "bây giờ" để đồng bộ offline chấp nhận lượt quét trước thời điểm thu hồi và từ chối lượt sau.
/// </summary>
public sealed class EventStaffDirectory(
    CatalogDbContext db,
    IOrganizationStaffDirectory organizations,
    TimeProvider? timeProvider = null) : IEventStaffDirectory
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<ScannerEligibility> GetScannerEligibilityAsync(
        Guid userId, Guid showId, DateTime at, CancellationToken cancellationToken = default)
    {
        var show = await (
            from s in db.Shows.AsNoTracking()
            join e in db.Events.AsNoTracking() on s.EventId equals e.Id
            where s.Id == showId
            select new { EventId = e.Id, e.OrganizationId })
            .FirstOrDefaultAsync(cancellationToken);
        if (show is null) return ScannerEligibility.Denied("show_not_found");

        var members = await db.EventMembers.AsNoTracking().Include(m => m.Roles)
            .Where(m => m.EventId == show.EventId && m.UserId == userId && m.JoinedAt <= at
                        && (m.RevokedAt == null || m.RevokedAt > at)
                        && (m.ExpiresAt == null || m.ExpiresAt > at)
                        // Vai trò phải có từ trước lúc quét: thêm soát vé lúc 10h không hợp lệ hóa lượt quét lúc 9h.
                        && m.Roles.Any(r => r.RoleCode == EventRoleCodes.Scanner && r.AssignedAt <= at))
            .OrderByDescending(m => m.JoinedAt)
            .ToListAsync(cancellationToken);
        if (members.Count == 0) return ScannerEligibility.Denied("not_event_scanner", show.EventId, show.OrganizationId);

        OrganizationMembershipSnapshot? membership = null;
        if (members.Any(m => m.Source == EventMemberSources.Internal))
            membership = await organizations.GetMembershipAsync(show.OrganizationId, userId, cancellationToken);

        string reason = "not_event_scanner";
        foreach (var member in members)
        {
            if (member.Source == EventMemberSources.Internal)
            {
                if (membership is null || membership.Status == "left") { reason = "org_left"; continue; }
                if (membership.Generation != member.OrganizationMembershipGeneration) { reason = "org_rejoined"; continue; }
                if (membership.Status == "suspended" && (membership.SuspendedAt is null || membership.SuspendedAt <= at))
                {
                    reason = "org_suspended";
                    continue;
                }
            }

            DateTime? validUntil = (member.ExpiresAt, member.RevokedAt) switch
            {
                ({ } e, { } r) => e < r ? e : r,
                ({ } e, null) => e,
                (null, { } r) => r,
                _ => null
            };
            return new ScannerEligibility(true, member.Id, show.EventId, show.OrganizationId, validUntil, null);
        }

        return ScannerEligibility.Denied(reason, show.EventId, show.OrganizationId);
    }

    public async Task<IReadOnlyList<EventStaffMemberDto>> ListEligibleScannersAsync(
        Guid eventId, CancellationToken cancellationToken = default)
    {
        var organizationId = await db.Events.AsNoTracking()
            .Where(e => e.Id == eventId).Select(e => (Guid?)e.OrganizationId).FirstOrDefaultAsync(cancellationToken);
        if (organizationId is null) return [];

        var now = _time.GetUtcNow().UtcDateTime;
        var members = await db.EventMembers.AsNoTracking()
            .Where(m => m.EventId == eventId && m.RevokedAt == null && (m.ExpiresAt == null || m.ExpiresAt > now)
                        && m.Roles.Any(r => r.RoleCode == EventRoleCodes.Scanner))
            .Select(m => new { m.Id, m.UserId, m.Source, m.OrganizationMembershipGeneration, m.ExpiresAt })
            .ToListAsync(cancellationToken);
        if (members.Count == 0) return [];

        var staff = (await organizations.ListActiveAsync(organizationId.Value, cancellationToken))
            .ToDictionary(s => s.UserId);
        var snapshots = await organizations.GetMembershipsAsync(organizationId.Value,
            members.Where(m => m.Source == EventMemberSources.Internal).Select(m => m.UserId).ToArray(), cancellationToken);
        var result = new List<EventStaffMemberDto>();
        foreach (var member in members)
        {
            staff.TryGetValue(member.UserId, out var person);
            if (member.Source == EventMemberSources.Internal)
            {
                if (person is null) continue;
                snapshots.TryGetValue(member.UserId, out var snapshot);
                if (snapshot?.IsActiveGeneration(member.OrganizationMembershipGeneration) != true) continue;
            }
            result.Add(new EventStaffMemberDto(member.Id, member.UserId, person?.Email, person?.DisplayName, member.Source, member.ExpiresAt));
        }
        return result.OrderBy(m => m.DisplayName ?? m.Email, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
