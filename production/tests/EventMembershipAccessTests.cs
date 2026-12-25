using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Application;
using Ticketing.Catalog.Application.EventMembers;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Infrastructure.Services;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>Phase 1.2: quyền cấp sự kiện, điều kiện người quét và vòng đời nhân sự sự kiện.</summary>
public sealed class EventMembershipAccessTests
{
    private static readonly DateTime Now = new(2027, 1, 10, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task OrganizationManager_GetsOrgManagerSet_WithoutScannerOrStaffManage()
    {
        await using var h = await Harness.CreateAsync();
        h.Members[(h.OrganizationId, h.Owner)] = Active(h.OrganizationId, h.Owner);
        h.Effects[h.Owner] = Allow(EventPermissionMatrix.OrganizationEventsManagePermission);

        var access = await h.Evaluator().GetAccessAsync(h.Owner, h.EventId);

        Assert.NotNull(access);
        Assert.Contains(EventAccessSources.Organization, access!.Sources);
        Assert.True(access.Has(EventPermissions.FinanceRead));
        Assert.False(access.Has(EventPermissions.StaffManage));
        Assert.False(access.Has(EventPermissions.ScannerEligible));
    }

    [Fact]
    public async Task DenyOverride_RemovesOrganizationSource()
    {
        await using var h = await Harness.CreateAsync();
        h.Members[(h.OrganizationId, h.Owner)] = Active(h.OrganizationId, h.Owner);
        h.Effects[h.Owner] = new Dictionary<string, IReadOnlyList<string>>
        {
            [EventPermissionMatrix.OrganizationEventsManagePermission] = ["allow", "deny"]
        };

        Assert.Null(await h.Evaluator().GetAccessAsync(h.Owner, h.EventId));
    }

    [Fact]
    public async Task FlagOff_KeepsOnlyCreatorSource()
    {
        await using var h = await Harness.CreateAsync(flag: false);
        h.Members[(h.OrganizationId, h.Creator)] = Active(h.OrganizationId, h.Creator);
        h.Effects[h.Creator] = Allow(EventPermissionMatrix.OrganizationEventsManagePermission, "catalog.events.update", "catalog.events.read.own");
        await h.AssignAsync(h.Creator, EventRoleCodes.Manager);

        var access = await h.Evaluator().GetAccessAsync(h.Creator, h.EventId);

        Assert.Equal([EventAccessSources.Creator], access!.Sources);
        Assert.True(access.Has(EventPermissions.Update));
        Assert.True(access.Has(EventPermissions.PayoutUpdate));
        Assert.False(access.Has(EventPermissions.FinanceRead));
    }

    [Fact]
    public async Task SuspendedCreator_LosesCreatorAccess()
    {
        await using var h = await Harness.CreateAsync();
        h.Members[(h.OrganizationId, h.Creator)] = Active(h.OrganizationId, h.Creator) with { Status = "suspended", SuspendedAt = Now.AddHours(-1) };
        h.Effects[h.Creator] = Allow("catalog.events.update");

        Assert.Null(await h.Evaluator().GetAccessAsync(h.Creator, h.EventId));
    }

    [Fact]
    public async Task InternalMember_LosesAccessAfterRejoin_AndShowsSuspended()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager);

        var active = await h.Evaluator().GetAccessAsync(staff, h.EventId);
        Assert.True(active!.Has(EventPermissions.Update));
        Assert.False(active.Has(EventPermissions.PayoutUpdate));

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Status = "suspended", SuspendedAt = Now };
        var suspended = await h.Evaluator().GetAccessAsync(staff, h.EventId);
        Assert.True(suspended!.MembershipSuspended);
        Assert.Empty(suspended.Permissions);

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Generation = 2 };
        var rejoined = await h.Evaluator().GetAccessAsync(staff, h.EventId);
        Assert.False(rejoined?.Has(EventPermissions.Read) == true);
    }

    [Fact]
    public async Task AccessibleEventIds_UnionsSources_AndSkipsExpired()
    {
        await using var h = await Harness.CreateAsync();
        var other = await h.AddEventAsync(Guid.NewGuid());
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager);
        await h.AssignAsync(staff, EventRoleCodes.Scanner, other, expiresAt: Now.AddMinutes(5));

        var ids = await h.Evaluator().AccessibleEventIdsAsync(staff, h.OrganizationId, EventPermissions.Read);
        Assert.Equal([h.EventId], ids);

        h.Clock.Advance(TimeSpan.FromMinutes(10));
        var scannerIds = await h.Evaluator().AccessibleEventIdsAsync(staff, h.OrganizationId, EventPermissions.ScannerEligible);
        Assert.Empty(scannerIds);
    }

    [Fact]
    public async Task ScannerEligibility_UsesScanTime_ForSuspensionAndExpiry()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Scanner, expiresAt: Now.AddHours(2));
        var directory = new EventStaffDirectory(h.Db, h.Directory, h.Clock);

        var ok = await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(1));
        Assert.True(ok.Eligible);
        Assert.Equal(Now.AddHours(2), ok.ValidUntil);
        Assert.False((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddHours(3))).Eligible);

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Status = "suspended", SuspendedAt = Now.AddMinutes(30) };
        Assert.True((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(10))).Eligible);
        Assert.False((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(40))).Eligible);
    }

    [Fact]
    public async Task StaffEligibility_RejectsSuspendedOrLeft_EvenWithFlagOff()
    {
        var org = Guid.NewGuid();
        var user = Guid.NewGuid();
        var show = Guid.NewGuid();
        OrganizationMembershipSnapshot? snapshot = new(org, user, "suspended", 1, Now);
        var eligibility = TestStaffEligibility.With((_, _) => snapshot);

        Assert.True(await eligibility.IsEligibleAsync(user, org, show, Now.AddMinutes(-1), CancellationToken.None));
        Assert.False(await eligibility.IsEligibleAsync(user, org, show, Now, CancellationToken.None));

        snapshot = snapshot with { Status = "left", SuspendedAt = null };
        Assert.False(await eligibility.IsEligibleAsync(user, org, show, Now.AddMinutes(-1), CancellationToken.None));

        snapshot = null;
        Assert.False(await eligibility.IsEligibleAsync(user, org, show, Now, CancellationToken.None));
    }

    [Fact]
    public async Task StaffEligibility_FlagOn_RequiresEventScanner()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var eligibility = new StaffCheckInEligibility(h.Directory, h.Flags, new EventStaffDirectory(h.Db, h.Directory, h.Clock));

        Assert.False(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, Now, CancellationToken.None));
        await h.AssignAsync(staff, EventRoleCodes.Scanner);
        Assert.True(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, Now, CancellationToken.None));
        Assert.False(await eligibility.IsEligibleAsync(staff, Guid.NewGuid(), h.ShowId, Now, CancellationToken.None));
    }

    [Fact]
    public async Task Assign_RejectsInactiveMember_UnavailableRole_AndDuplicate()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();

        var notMember = await Assert.ThrowsAsync<ValidationException>(() => h.AssignAsync(staff, EventRoleCodes.Manager));
        Assert.Equal(BusinessErrorCodes.EventMemberNotEligible, notMember.ErrorCode);

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var role = await Assert.ThrowsAsync<ValidationException>(() => h.AssignAsync(staff, EventRoleCodes.Accountant));
        Assert.Equal(BusinessErrorCodes.EventRoleNotAvailable, role.ErrorCode);

        await h.AssignAsync(staff, EventRoleCodes.Manager);
        var duplicate = await Assert.ThrowsAsync<ConflictException>(() => h.AssignAsync(staff, EventRoleCodes.Scanner));
        Assert.Equal(BusinessErrorCodes.EventMemberAlreadyAssigned, duplicate.ErrorCode);
        Assert.Contains(h.Audit.Entries, e => e.Action == "event.member.assign");
    }

    [Fact]
    public async Task Assign_ReplacesRowFromPreviousGeneration()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var first = await h.AssignAsync(staff, EventRoleCodes.Scanner);

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Generation = 2 };
        var second = await h.AssignAsync(staff, EventRoleCodes.Manager);

        Assert.NotEqual(first.Id, second.Id);
        var old = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == first.Id);
        Assert.Equal(EventMemberRevokeReasons.Replaced, old.RevokeReason);
        Assert.Contains(await h.WrittenAsync(), m => m.EventType == EventMembershipEventTypes.ScannerAccessChanged && m.AggregateId == first.Id.ToString());
    }

    [Fact]
    public async Task Update_ChecksRowVersion_AndRemovingScannerEmitsRevocation()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Scanner, extraRole: EventRoleCodes.Manager);

        var stale = await Assert.ThrowsAsync<ConflictException>(() => h.Service().UpdateAsync(
            h.EventId, member.Id, new UpdateEventMemberRequest([EventRoleCodes.Manager], null, false, member.RowVersion + 1), h.Owner, default));
        Assert.Equal(BusinessErrorCodes.EventMemberVersionConflict, stale.ErrorCode);

        var updated = await h.Service().UpdateAsync(
            h.EventId, member.Id, new UpdateEventMemberRequest([EventRoleCodes.Manager], null, false, member.RowVersion), h.Owner, default);

        Assert.Equal([EventRoleCodes.Manager], updated.Roles);
        Assert.NotEqual(member.Id, updated.Id);
        var change = Assert.Single(await h.WrittenAsync(), m => m.EventType == EventMembershipEventTypes.ScannerAccessChanged);
        Assert.Equal(member.Id.ToString(), change.AggregateId);
        Assert.Contains("\"ScannerActive\":false", change.PayloadJson);
        Assert.Contains(EventMemberRevokeReasons.RoleRemoved, change.PayloadJson);
    }

    /// <summary>
    /// Gỡ soát vé đóng bản ghi cũ (giữ vai trò làm lịch sử) và mở bản ghi mới: lượt quét offline
    /// trước lúc gỡ vẫn hợp lệ khi đồng bộ muộn, lượt sau thì không.
    /// </summary>
    [Fact]
    public async Task RemovingScanner_KeepsOfflineHistory_AndStartsNewRecord()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Scanner, extraRole: EventRoleCodes.Manager);
        h.Clock.Advance(TimeSpan.FromMinutes(30));

        var updated = await h.Service().UpdateAsync(
            h.EventId, member.Id, new UpdateEventMemberRequest([EventRoleCodes.Manager], null, false, member.RowVersion), h.Owner, default);

        var directory = new EventStaffDirectory(h.Db, h.Directory, h.Clock);
        var before = await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(10));
        Assert.True(before.Eligible);
        Assert.Equal(member.Id, before.EventMemberId);
        Assert.Equal(Now.AddMinutes(30), before.ValidUntil);
        Assert.False((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(31))).Eligible);

        var old = await h.Db.EventMembers.AsNoTracking().Include(m => m.Roles).SingleAsync(m => m.Id == member.Id);
        Assert.Equal(EventMemberRevokeReasons.RoleRemoved, old.RevokeReason);
        Assert.Contains(EventRoleCodes.Scanner, old.RoleCodes);
        var current = await h.Db.EventMembers.AsNoTracking().Include(m => m.Roles).SingleAsync(m => m.Id == updated.Id);
        Assert.Null(current.RevokedAt);
        Assert.Equal([EventRoleCodes.Manager], current.RoleCodes);
        Assert.True((await h.Evaluator().GetAccessAsync(staff, h.EventId))!.Has(EventPermissions.Update));
    }

    /// <summary>
    /// Thu hồi rồi phân công lại trước khi Admission nhận tin thu hồi: ca cấp theo bản ghi cũ
    /// không có hiệu lực lại, ca theo bản ghi mới thì có; lượt quét trước lúc thu hồi vẫn hợp lệ.
    /// </summary>
    [Fact]
    public async Task Reassignment_DoesNotReviveShiftBoundToPreviousRecord()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var first = await h.AssignAsync(staff, EventRoleCodes.Scanner);
        h.Clock.Advance(TimeSpan.FromMinutes(10));
        await h.Service().RevokeAsync(h.EventId, first.Id, first.RowVersion, h.Owner, default);
        h.Clock.Advance(TimeSpan.FromMinutes(10));
        var second = await h.AssignAsync(staff, EventRoleCodes.Scanner);
        var eligibility = new StaffCheckInEligibility(h.Directory, h.Flags, new EventStaffDirectory(h.Db, h.Directory, h.Clock));
        var at = Now.AddMinutes(30);

        Assert.False(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, at, first.Id, default));
        Assert.True(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, at, second.Id, default));
        Assert.True(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, Now.AddMinutes(5), first.Id, default));
        Assert.True(await eligibility.IsEligibleAsync(staff, h.OrganizationId, h.ShowId, at, null, default));
    }

    /// <summary>Thêm soát vé vào bản ghi có sẵn: lượt quét trước lúc thêm không hợp lệ.</summary>
    [Fact]
    public async Task ScannerAddedLater_IsNotEligibleBeforeRoleWasAssigned()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Manager);
        h.Clock.Advance(TimeSpan.FromHours(1));
        await h.Service().UpdateAsync(h.EventId, member.Id,
            new UpdateEventMemberRequest([EventRoleCodes.Manager, EventRoleCodes.Scanner], null, false, member.RowVersion), h.Owner, default);

        var directory = new EventStaffDirectory(h.Db, h.Directory, h.Clock);
        Assert.False((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(30))).Eligible);
        Assert.True((await directory.GetScannerEligibilityAsync(staff, h.ShowId, Now.AddMinutes(61))).Eligible);
    }

    /// <summary>Bản ghi quá hạn hoặc thuộc lần tham gia BTC trước không còn quyền: /access trả 404.</summary>
    [Fact]
    public async Task Access_IsNull_WhenOnlyAnInactiveRecordRemains()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager, expiresAt: Now.AddMinutes(5));
        Assert.NotNull(await h.Evaluator().GetAccessAsync(staff, h.EventId));

        h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Null(await h.Evaluator().GetAccessAsync(staff, h.EventId));

        var other = Guid.NewGuid();
        h.Members[(h.OrganizationId, other)] = Active(h.OrganizationId, other);
        await h.AssignAsync(other, EventRoleCodes.Manager);
        h.Members[(h.OrganizationId, other)] = Active(h.OrganizationId, other) with { Generation = 2 };
        Assert.Null(await h.Evaluator().GetAccessAsync(other, h.EventId));

        h.Members[(h.OrganizationId, other)] = Active(h.OrganizationId, other) with { Status = "suspended", SuspendedAt = Now };
        var suspended = await h.Evaluator().GetAccessAsync(other, h.EventId);
        Assert.True(suspended!.MembershipSuspended);
        Assert.Empty(suspended.Permissions);
    }

    [Fact]
    public async Task Update_RejectsExpiredRecord_BeforeWorkerClosesIt()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Scanner, expiresAt: Now.AddMinutes(5));
        h.Clock.Advance(TimeSpan.FromHours(1));

        var cleared = await Assert.ThrowsAsync<ConflictException>(() => h.Service().UpdateAsync(
            h.EventId, member.Id, new UpdateEventMemberRequest(null, null, true, member.RowVersion), h.Owner, default));
        Assert.Equal(BusinessErrorCodes.EventMemberExpired, cleared.ErrorCode);
        var extended = await Assert.ThrowsAsync<ConflictException>(() => h.Service().UpdateAsync(
            h.EventId, member.Id, new UpdateEventMemberRequest(null, Now.AddDays(1), false, member.RowVersion), h.Owner, default));
        Assert.Equal(BusinessErrorCodes.EventMemberExpired, extended.ErrorCode);

        var row = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(Now.AddMinutes(5), row.ExpiresAt);
        Assert.Contains(await h.Service().ListCandidatesAsync(h.EventId, default), c => c.UserId == staff);
    }

    /// <summary>Phân công lại người đã quá hạn (worker chưa chạy): bản ghi cũ kết thúc tại hạn đã đặt.</summary>
    [Fact]
    public async Task Reassign_AfterExpiry_EndsOldRecordAtItsExpiry()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var old = await h.AssignAsync(staff, EventRoleCodes.Scanner, expiresAt: Now.AddMinutes(5));
        h.Clock.Advance(TimeSpan.FromHours(2));

        await h.AssignAsync(staff, EventRoleCodes.Scanner);
        var row = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == old.Id);
        Assert.Equal(Now.AddMinutes(5), row.RevokedAt);
        Assert.Equal(EventMemberRevokeReasons.Expired, row.RevokeReason);
    }

    /// <summary>PATCH trả hồ sơ đầy đủ cả khi thành viên đang tạm ngưng.</summary>
    [Fact]
    public async Task Update_ReturnsProfileOfSuspendedMember()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Manager);
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Status = "suspended", SuspendedAt = Now };

        var updated = await h.Service().UpdateAsync(h.EventId, member.Id,
            new UpdateEventMemberRequest(null, Now.AddDays(3), false, member.RowVersion), h.Owner, default);
        Assert.Equal($"{staff:N}@example.test", updated.Email);
    }

    /// <summary>Admin thứ hai lưu bằng phiên bản cũ sau khi admin đầu gỡ soát vé (bản ghi bị thay): 409.</summary>
    [Fact]
    public async Task Update_OnReplacedRecordWithStaleVersion_IsConflict()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Manager, extraRole: EventRoleCodes.Scanner);
        await h.Service().UpdateAsync(h.EventId, member.Id,
            new UpdateEventMemberRequest([EventRoleCodes.Manager], null, false, member.RowVersion), h.Owner, default);

        var stale = await Assert.ThrowsAsync<ConflictException>(() => h.Service().UpdateAsync(h.EventId, member.Id,
            new UpdateEventMemberRequest([EventRoleCodes.Manager, EventRoleCodes.Scanner], null, false, member.RowVersion), h.Owner, default));
        Assert.Equal(BusinessErrorCodes.EventMemberVersionConflict, stale.ErrorCode);
    }

    /// <summary>Nhân sự đang tạm ngưng vẫn hiện tên và email trong danh sách nhân sự sự kiện.</summary>
    [Fact]
    public async Task List_KeepsProfileOfSuspendedMember()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager);
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Status = "suspended", SuspendedAt = Now };

        var row = Assert.Single((await h.Service().ListAsync(h.EventId, default)).Members, m => m.UserId == staff);
        Assert.Equal(EventMemberStatuses.Suspended, row.Status);
        Assert.Equal($"{staff:N}@example.test", row.Email);
    }

    [Fact]
    public async Task Candidates_IncludeMemberWhoRejoinedOrganization()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager);
        Assert.DoesNotContain(await h.Service().ListCandidatesAsync(h.EventId, default), c => c.UserId == staff);

        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Generation = 2 };

        Assert.Contains(await h.Service().ListCandidatesAsync(h.EventId, default), c => c.UserId == staff);
        await h.AssignAsync(staff, EventRoleCodes.Manager);
    }

    [Fact]
    public async Task RevokeForOrganizationLeft_IsIdempotent_AndKeepsExternalRows()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        await h.AssignAsync(staff, EventRoleCodes.Scanner);
        var leftAt = new DateTimeOffset(Now.AddMinutes(15));

        Assert.Equal(1, await h.Service().RevokeForOrganizationLeftAsync(h.OrganizationId, staff, 1, leftAt, default));
        Assert.Equal(0, await h.Service().RevokeForOrganizationLeftAsync(h.OrganizationId, staff, 1, leftAt, default));
        var row = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.UserId == staff);
        Assert.Equal(EventMemberRevokeReasons.OrganizationLeft, row.RevokeReason);
        Assert.Equal(leftAt.UtcDateTime, row.RevokedAt);
    }

    /// <summary>
    /// Rời BTC rồi quay lại và được phân công lại trước khi tin rời được xử lý: bản ghi cũ (đã bị
    /// thay lúc phân công lại) lùi về đúng lúc rời; bản ghi của lần tham gia mới không bị đụng.
    /// </summary>
    [Fact]
    public async Task RevokeForOrganizationLeft_MovesRecordClosedLaterBackToLeaveTime()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var old = await h.AssignAsync(staff, EventRoleCodes.Scanner);
        var leftAt = new DateTimeOffset(Now.AddMinutes(10));
        h.Clock.Advance(TimeSpan.FromHours(1));
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff) with { Generation = 2 };
        var current = await h.AssignAsync(staff, EventRoleCodes.Scanner);

        Assert.Equal(1, await h.Service().RevokeForOrganizationLeftAsync(h.OrganizationId, staff, 1, leftAt, default));
        Assert.Equal(0, await h.Service().RevokeForOrganizationLeftAsync(h.OrganizationId, staff, 1, leftAt, default));
        var oldRow = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == old.Id);
        Assert.Equal(leftAt.UtcDateTime, oldRow.RevokedAt);
        Assert.Equal(EventMemberRevokeReasons.Replaced, oldRow.RevokeReason);
        Assert.Null((await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == current.Id)).RevokedAt);
    }

    [Fact]
    public async Task CloseExpired_RevokesAtTheConfiguredExpiry()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        var member = await h.AssignAsync(staff, EventRoleCodes.Scanner, expiresAt: Now.AddMinutes(5));
        h.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, await h.Service().CloseExpiredAsync(100, default));

        var row = await h.Db.EventMembers.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(EventMemberRevokeReasons.Expired, row.RevokeReason);
        Assert.Equal(Now.AddMinutes(5), row.RevokedAt);
    }

    [Fact]
    public async Task List_ShowsInheritedManagers_AndCandidatesSkipAssigned()
    {
        await using var h = await Harness.CreateAsync();
        var staff = Guid.NewGuid();
        var other = Guid.NewGuid();
        h.Members[(h.OrganizationId, h.Owner)] = Active(h.OrganizationId, h.Owner);
        h.Members[(h.OrganizationId, staff)] = Active(h.OrganizationId, staff);
        h.Members[(h.OrganizationId, other)] = Active(h.OrganizationId, other);
        h.Effects[h.Owner] = Allow(EventPermissionMatrix.OrganizationEventsManagePermission);
        await h.AssignAsync(staff, EventRoleCodes.Manager);

        var list = await h.Service().ListAsync(h.EventId, default);
        var candidates = await h.Service().ListCandidatesAsync(h.EventId, default);

        Assert.Equal(staff, Assert.Single(list.Members).UserId);
        Assert.Equal(h.Owner, Assert.Single(list.InheritedManagers).UserId);
        Assert.DoesNotContain(candidates, c => c.UserId == staff);
        Assert.Contains(candidates, c => c.UserId == other);
    }

    private static OrganizationMembershipSnapshot Active(Guid org, Guid user) => new(org, user, "active", 1, null);

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Allow(params string[] keys) =>
        keys.ToDictionary(k => k, _ => (IReadOnlyList<string>)["allow"]);

    private sealed class Harness : IAsyncDisposable
    {
        public CatalogDbContext Db { get; }
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid Creator { get; } = Guid.NewGuid();
        public Guid Owner { get; } = Guid.NewGuid();
        public Guid EventId { get; private set; }
        public Guid ShowId { get; private set; }
        public Dictionary<(Guid, Guid), OrganizationMembershipSnapshot> Members { get; } = [];
        public Dictionary<Guid, IReadOnlyDictionary<string, IReadOnlyList<string>>> Effects { get; } = [];
        public ManualClock Clock { get; } = new(Now);
        public InMemoryAuditLogWriter Audit { get; } = new();
        public InMemoryOutboxRepository Outbox { get; } = new();
        public async Task<IReadOnlyList<OutboxMessage>> WrittenAsync() => await Outbox.ClaimPendingAsync(100);
        public FakeDirectory Directory { get; }
        public FakeFlags Flags { get; }

        private Harness(bool flag)
        {
            Db = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
                .UseInMemoryDatabase($"event-membership-{Guid.NewGuid():N}").Options);
            Directory = new FakeDirectory(Members);
            Flags = new FakeFlags(flag);
        }

        public static async Task<Harness> CreateAsync(bool flag = true)
        {
            var h = new Harness(flag);
            h.EventId = await h.AddEventAsync(h.Creator);
            return h;
        }

        public async Task<Guid> AddEventAsync(Guid organizerId)
        {
            var start = Now.AddDays(3);
            var ev = Event.Create("Sự kiện", null, null, EventMode.Online, null, null, null, null, null, null, null, null,
                null, null, null, null, null, null, null, organizerId, start, start.AddDays(1), organizationId: OrganizationId);
            var show = ev.AddShow(start.AddHours(1), start.AddHours(5));
            Db.Events.Add(ev);
            await Db.SaveChangesAsync();
            Db.ChangeTracker.Clear();
            if (ShowId == Guid.Empty) ShowId = show.Id;
            return ev.Id;
        }

        public EventAccessEvaluator Evaluator() => new(Db, Directory, new FakeDecisions(Effects), Flags, Clock);

        public EventMembershipService Service() => new(Db, Directory, new FakeDecisions(Effects), Outbox, Audit, Clock);

        public Task<EventMemberDto> AssignAsync(Guid userId, string role, Guid? eventId = null, DateTime? expiresAt = null, string? extraRole = null) =>
            Service().AssignInternalAsync(eventId ?? EventId,
                new AssignEventMemberRequest(userId, extraRole is null ? [role] : [role, extraRole], expiresAt), Owner, default);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class ManualClock(DateTime start) : TimeProvider
    {
        private DateTimeOffset _now = new(start);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeFlags(bool eventMembership) : IFeatureFlags
    {
        public bool IsEnabled(string feature) => feature == FeatureNames.EventMembershipV1 && eventMembership;
    }

    private sealed class FakeDecisions(Dictionary<Guid, IReadOnlyDictionary<string, IReadOnlyList<string>>> effects)
        : global::Ticketing.Core.Contracts.IAuthorizationDecisionService
    {
        public Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult(effects.TryGetValue(userId, out var e) && e.ContainsKey(permissionKey));

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CollectPermissionEffectsAsync(Guid userId, Guid? orgId, CancellationToken cancellationToken = default) =>
            Task.FromResult(effects.TryGetValue(userId, out var e) ? e : new Dictionary<string, IReadOnlyList<string>>());
    }

    private sealed class FakeDirectory(Dictionary<(Guid, Guid), OrganizationMembershipSnapshot> members) : IOrganizationStaffDirectory
    {
        public Task<IReadOnlyList<OrganizationStaffMember>> ListActiveAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationStaffMember>>(members.Values
                .Where(m => m.OrganizationId == organizationId && m.IsActive)
                .Select(m => new OrganizationStaffMember(m.UserId, $"{m.UserId:N}@example.test", null))
                .ToArray());

        public Task<bool> IsActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(members.TryGetValue((organizationId, userId), out var m) && m.IsActive);

        public Task<IReadOnlyDictionary<Guid, OrganizationStaffMember>> GetProfilesAsync(
            Guid organizationId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, OrganizationStaffMember>>(members.Values
                .Where(m => m.OrganizationId == organizationId && m.Status != "left" && userIds.Contains(m.UserId))
                .ToDictionary(m => m.UserId, m => new OrganizationStaffMember(m.UserId, $"{m.UserId:N}@example.test", null)));

        public Task<OrganizationMembershipSnapshot?> GetMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(members.TryGetValue((organizationId, userId), out var m) ? m : null);

        public Task<IReadOnlyList<OrganizationMembershipSnapshot>> ListMembershipsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationMembershipSnapshot>>(members.Values.Where(m => m.UserId == userId).ToArray());
    }
}
