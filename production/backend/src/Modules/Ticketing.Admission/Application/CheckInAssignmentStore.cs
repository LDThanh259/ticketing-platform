using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>Phân công quét vé của một staff tại một show/cổng (D8 Option B).</summary>
public sealed record AssignmentGrantRequest(
    Guid StaffUserId,
    Guid ShowId,
    Guid GateId,
    Guid OrganizationId,
    Guid GrantedBy,
    string Permission,
    DateTime ValidFrom,
    DateTime? ValidUntil,
    string? OverrideReason = null,
    Guid? EventMemberId = null,
    // Máy chủ tự đặt: người gọi không gửi validFrom, nên ValidFrom là "bây giờ". Không nhận từ JSON.
    [property: System.Text.Json.Serialization.JsonIgnore] bool ValidFromDefaulted = false);

public sealed record ActiveCheckInScope(
    Guid AssignmentId,
    Guid ShowId,
    Guid GateId,
    string GateCode,
    string GateName)
{
    /// <summary>Tổ chức ghi trên ca; không trả ra client.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid OrganizationId { get; init; }

    /// <summary>Lần tham gia sự kiện mà ca được cấp theo; null với ca cũ. Không trả ra client.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? EventMemberId { get; init; }
}

/// <summary>Ca còn hiệu lực tại (show, gate): tổ chức và lần tham gia sự kiện ghi trên ca.</summary>
public sealed record ActiveAssignmentScope(Guid OrganizationId, Guid? EventMemberId);

/// <summary>
/// Nguồn sự thật cho "staff này có được phép quét vé ở show/cổng này không" (D8).
///
/// <para><b>Đọc ở mỗi request, không cache vào claim.</b> Lý do: thu hồi phải có hiệu lực ở
/// request kế tiếp. Nếu nhét assignment vào token/claim thì một nhân viên bị thu hồi vẫn quét
/// được cho tới khi token hết hạn — đúng cái lỗi mà D8 nói phải tránh.</para>
/// </summary>
public sealed class CheckInAssignmentStore(AdmissionDbContext db)
{
    /// <summary>
    /// Khóa theo một lần tham gia sự kiện, đến hết transaction đang mở. Cấp ca và tin thay đổi
    /// quyền soát vé cùng lấy khóa này: cấp ca kiểm lại điều kiện soát vé dưới khóa, tin thu hồi
    /// chỉ chạy khi ca vừa cấp đã commit, nên không có ca nào lọt giữa hai bước. Provider không
    /// quan hệ (test in-memory) hoặc không có transaction thì bỏ qua.
    /// </summary>
    public async Task LockEventMemberAsync(Guid eventMemberId, CancellationToken ct)
    {
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is null) return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({eventMemberId.ToString()}, 7041))", ct);
    }

    /// <summary>
    /// Đóng ca nhưng không lùi mốc đã có: ghi <paramref name="at"/> chỉ khi ca chưa đóng hoặc đóng muộn
    /// hơn. Điều kiện nằm trong câu UPDATE nên tin thu hồi và lệnh cấp lại chạy song song vẫn giữ
    /// mốc sớm nhất (Postgres đánh giá lại WHERE sau khi chờ khóa dòng).
    /// </summary>
    private async Task<int> CloseNoLaterThanAsync(IQueryable<CheckInAssignment> rows, DateTime at, DateTime now, CancellationToken ct)
    {
        rows = rows.Where(a => a.RevokedAt == null || a.RevokedAt > at);
        if (db.Database.IsRelational())
            return await rows.ExecuteUpdateAsync(s => s.SetProperty(a => a.RevokedAt, at).SetProperty(a => a.UpdatedAt, now), ct);
        var tracked = await rows.ToListAsync(ct);
        foreach (var row in tracked)
        {
            row.RevokedAt = at;
            row.UpdatedAt = now;
        }
        if (tracked.Count > 0) await db.SaveChangesAsync(ct);
        return tracked.Count;
    }

    /// <summary>Postgres lưu timestamp tới micro giây: so sánh ở cùng độ chính xác.</summary>
    private static DateTime? Micro(DateTime? value) =>
        value is DateTime v ? new DateTime(v.Ticks - v.Ticks % 10, v.Kind) : null;

    /// <summary>
    /// Kiểm tra staff còn phân công tại (show, gate) tại thời điểm <paramref name="now"/>.
    ///
    /// <para>Chỉ dòng CÒN HIỆU LỰC mới được tính: chưa tới <c>ValidFrom</c>, đã qua
    /// <c>ValidUntil</c>, hoặc đã bị thu hồi (<c>RevokedAt</c>) đều trả false. Cột
    /// <c>Permission</c> được so khớp với <see cref="AdmissionPermissions.CheckInExecute"/> —
    /// một assignment cấp quyền khác (ví dụ chỉ được xem lịch sử cổng) không mở quyền quét vé.</para>
    /// </summary>
    public async Task<bool> IsAssignedAsync(
        Guid staffUserId, Guid showId, Guid gateId, DateTime now, CancellationToken ct)
        => await FindActiveScopeAsync(staffUserId, showId, gateId, now, ct) is not null;

    /// <summary>Tổ chức của ca còn hiệu lực tại (show, gate); null khi không có ca.</summary>
    public async Task<Guid?> FindActiveOrganizationAsync(
        Guid staffUserId, Guid showId, Guid gateId, DateTime now, CancellationToken ct)
        => (await FindActiveScopeAsync(staffUserId, showId, gateId, now, ct))?.OrganizationId;

    /// <summary>Ca còn hiệu lực tại (show, gate); null khi không có ca.</summary>
    public async Task<ActiveAssignmentScope?> FindActiveScopeAsync(
        Guid staffUserId, Guid showId, Guid gateId, DateTime now, CancellationToken ct)
    {
        return await db.Assignments.AsNoTracking().Where(
            a => a.StaffUserId == staffUserId
                 && a.ShowId == showId
                 && a.GateId == gateId
                 && a.Permission == AdmissionPermissions.CheckInExecute
                 && a.RevokedAt == null
                 && a.ValidFrom <= now
                 && (a.ValidUntil == null || a.ValidUntil > now))
            .Select(a => new ActiveAssignmentScope(a.OrganizationId, a.EventMemberId))
            .FirstOrDefaultAsync(ct);
    }

    public Task<List<ActiveCheckInScope>> ListActiveCheckInScopesAsync(
        Guid staffUserId, DateTime now, CancellationToken ct) =>
        (from assignment in db.Assignments.AsNoTracking()
         join gate in db.Gates.AsNoTracking()
             on new { assignment.GateId, assignment.ShowId }
             equals new { GateId = gate.Id, gate.ShowId }
         where assignment.StaffUserId == staffUserId
               && assignment.Permission == AdmissionPermissions.CheckInExecute
               && assignment.RevokedAt == null
               && assignment.ValidFrom <= now
               && (assignment.ValidUntil == null || assignment.ValidUntil > now)
               && gate.Status == GateStatus.Active
         orderby assignment.ShowId, gate.Code
         select new ActiveCheckInScope(
             assignment.Id, assignment.ShowId, gate.Id, gate.Code, gate.Name)
         { OrganizationId = assignment.OrganizationId, EventMemberId = assignment.EventMemberId })
        .ToListAsync(ct);

    /// <summary>Danh sách phân công còn hiệu lực của một staff (dùng cho chẩn đoán/audit).</summary>
    public Task<List<CheckInAssignment>> ListActiveAsync(Guid staffUserId, DateTime now, CancellationToken ct) =>
        db.Assignments.AsNoTracking()
            .Where(a => a.StaffUserId == staffUserId
                        && a.RevokedAt == null
                        && a.ValidFrom <= now
                        && (a.ValidUntil == null || a.ValidUntil > now))
            .OrderBy(a => a.ShowId).ThenBy(a => a.GateId)
            .ToListAsync(ct);

    public Task<List<CheckInAssignment>> ListForShowAsync(Guid showId, Guid organizationId, CancellationToken ct) =>
        db.Assignments.AsNoTracking()
            .Where(a => a.ShowId == showId && a.OrganizationId == organizationId)
            .OrderBy(a => a.GateId).ThenBy(a => a.StaffUserId)
            .ToListAsync(ct);

    /// <summary>
    /// Cấp phân công. Mỗi (staff, show, gate) chỉ có một dòng còn mở: cấp lại y hệt trả dòng đó
    /// (idempotent); cấp lại khác đi thì đóng dòng cũ và tạo dòng mới để giữ lịch sử ca trực.
    ///
    /// <para><b>Không lọc theo tổ chức khi tìm dòng hiện có, mà từ chối nếu lệch.</b> Nếu lọc
    /// theo tổ chức thì hai tổ chức cùng cấp cho một (staff, show, gate) sẽ tạo ra hai dòng,
    /// mà <see cref="IsAssignedAsync"/> không lọc tổ chức — nghĩa là phân công của tổ chức B vẫn
    /// mở quyền quét cho nhân viên của tổ chức A. Lọc và chặn thay vì tạo dòng thứ hai.</para>
    ///
    /// <para><b>Trả về <c>null</c> khi dòng hiện có thuộc tổ chức khác</b> — đó là lỗ hổng
    /// chuyển phân công qua ranh giới tenant, không phải idempotent: cùng một show/cổng chỉ có
    /// một tổ chức sở hữu (đã kiểm lúc cấp), nên "cấp lại" vào tổ chức khác không có nghĩa.</para>
    /// </summary>
    public async Task<CheckInAssignment?> GrantAsync(AssignmentGrantRequest request, DateTime now, CancellationToken ct)
    {
        var existing = await db.Assignments
            .Where(a => a.StaffUserId == request.StaffUserId
                        && a.ShowId == request.ShowId
                        && a.GateId == request.GateId
                        && a.RevokedAt == null)
            .SingleOrDefaultAsync(ct);

        if (existing is not null)
        {
            if (existing.OrganizationId != request.OrganizationId) return null;

            // Cấp lại y hệt: idempotent, trả dòng hiện có. Không gửi validFrom thì giờ bắt đầu là lúc
            // gọi, khác nhau giữa hai lần gọi: ca đang mở đã bắt đầu từ trước được coi là cùng giờ.
            var sameStart = Micro(existing.ValidFrom) == Micro(request.ValidFrom)
                || (request.ValidFromDefaulted && existing.ValidFrom <= request.ValidFrom);
            if (existing.Permission == request.Permission
                && sameStart
                && Micro(existing.ValidUntil) == Micro(request.ValidUntil)
                && existing.EventMemberId == request.EventMemberId)
                return existing;

            // Đổi bản ghi nhân sự, hiệu lực hay quyền: đóng ca cũ từ bây giờ và tạo ca mới, không
            // sửa tại chỗ. Lượt quét offline trước lúc cấp lại vẫn đối chiếu được với ca cũ, và
            // tin thay đổi quyền soát vé đến muộn (đã phát trước lúc cấp lại) không áp lên ca mới.
            // Tin thu hồi có thể đã ghi mốc sớm hơn kể từ lúc đọc dòng: không ghi đè.
            await CloseNoLaterThanAsync(db.Assignments.Where(a => a.Id == existing.Id), now, now, ct);
            db.Entry(existing).State = EntityState.Detached;
        }

        var assignment = new CheckInAssignment
        {
            Id = Guid.NewGuid(),
            StaffUserId = request.StaffUserId,
            ShowId = request.ShowId,
            GateId = request.GateId,
            OrganizationId = request.OrganizationId,
            Permission = request.Permission,
            ValidFrom = request.ValidFrom,
            ValidUntil = request.ValidUntil,
            GrantedBy = request.GrantedBy,
            EventMemberId = request.EventMemberId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        return assignment;
    }

    /// <summary>
    /// Thu hồi phân công. Idempotent: thu hồi một dòng đã thu hồi không lỗi, vẫn trả về dòng đó
    /// để audit ghi đúng sự kiện.
    ///
    /// <para><paramref name="organizationId"/> lọc ngay trong truy vấn: người có quyền ở tổ
    /// chức A thu hồi phân công của tổ chức B phải nhận 404 y hệt "không tồn tại", vừa chặn
    /// được vượt scope vừa không lộ ra sự tồn tại của phân công ngoài phạm vi.</para>
    /// </summary>
    /// <summary>
    /// Áp thay đổi quyền soát vé của một lần tham gia sự kiện lên các ca còn mở trỏ tới nó: thu hồi
    /// từ <paramref name="occurredAt"/> hoặc kẹp hạn. Chạy lại không đổi thêm gì.
    ///
    /// <para>Kẹp hạn chỉ áp lên ca cấp trước <paramref name="occurredAt"/>. Ca cấp sau đó đã được kẹp
    /// theo hạn mới nhất lúc cấp; tin cũ đến muộn (ví dụ rút hạn rồi gia hạn) không được cắt nó.
    /// Thu hồi thì áp lên mọi ca của bản ghi: bản ghi đã thu hồi không cấp được ca mới.</para>
    ///
    /// <para>Thu hồi giữ mốc sớm nhất, kể cả trên ca đã đóng vì lý do khác (ví dụ cấp lại lúc 11h
    /// trước khi tin thu hồi lúc 10h được xử lý): lượt quét offline lúc 10h30 phải bị từ chối.</para>
    /// </summary>
    public async Task<int> ApplyEventMemberChangeAsync(
        Guid eventMemberId, bool scannerActive, DateTime? validUntil, DateTime occurredAt, DateTime now, CancellationToken ct)
    {
        var ownTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        await using (ownTransaction)
        {
            await LockEventMemberAsync(eventMemberId, ct);
            var changed = 0;
            if (!scannerActive)
            {
                changed = await CloseNoLaterThanAsync(
                    db.Assignments.Where(a => a.EventMemberId == eventMemberId), occurredAt, now, ct);
            }
            else if (validUntil is DateTime until)
            {
                var open = await db.Assignments
                    .Where(a => a.EventMemberId == eventMemberId && a.RevokedAt == null && a.CreatedAt <= occurredAt
                                && (a.ValidUntil == null || a.ValidUntil > until))
                    .ToListAsync(ct);
                foreach (var assignment in open)
                {
                    assignment.ValidUntil = until;
                    assignment.UpdatedAt = now;
                }
                changed = open.Count;
                if (changed > 0) await db.SaveChangesAsync(ct);
            }
            if (ownTransaction is not null) await ownTransaction.CommitAsync(ct);
            return changed;
        }
    }

    public async Task<CheckInAssignment?> RevokeAsync(
        Guid assignmentId, Guid organizationId, DateTime now, CancellationToken ct)
    {
        var assignment = await db.Assignments
            .SingleOrDefaultAsync(x => x.Id == assignmentId && x.OrganizationId == organizationId, ct);
        if (assignment is null) return null;
        if (assignment.RevokedAt is null)
        {
            // Cùng UPDATE có điều kiện với cấp lại và tin thu hồi: không ghi đè mốc sớm hơn vừa có.
            await CloseNoLaterThanAsync(db.Assignments.Where(a => a.Id == assignment.Id), now, now, ct);
            if (db.Database.IsRelational()) await db.Entry(assignment).ReloadAsync(ct);
        }
        return assignment;
    }
}
