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
    DateTime? ValidUntil);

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
    /// Kiểm tra staff còn phân công tại (show, gate) tại thời điểm <paramref name="now"/>.
    ///
    /// <para>Chỉ dòng CÒN HIỆU LỰC mới được tính: chưa tới <c>ValidFrom</c>, đã qua
    /// <c>ValidUntil</c>, hoặc đã bị thu hồi (<c>RevokedAt</c>) đều trả false. Cột
    /// <c>Permission</c> được so khớp với <see cref="AdmissionPermissions.CheckInExecute"/> —
    /// một assignment cấp quyền khác (ví dụ chỉ được xem lịch sử cổng) không mở quyền quét vé.</para>
    /// </summary>
    public async Task<bool> IsAssignedAsync(
        Guid staffUserId, Guid showId, Guid gateId, DateTime now, CancellationToken ct)
    {
        return await db.Assignments.AsNoTracking().AnyAsync(
            a => a.StaffUserId == staffUserId
                 && a.ShowId == showId
                 && a.GateId == gateId
                 && a.Permission == AdmissionPermissions.CheckInExecute
                 && a.RevokedAt == null
                 && a.ValidFrom <= now
                 && (a.ValidUntil == null || a.ValidUntil > now),
            ct);
    }

    /// <summary>Danh sách phân công còn hiệu lực của một staff (dùng cho chẩn đoán/audit).</summary>
    public Task<List<CheckInAssignment>> ListActiveAsync(Guid staffUserId, DateTime now, CancellationToken ct) =>
        db.Assignments.AsNoTracking()
            .Where(a => a.StaffUserId == staffUserId
                        && a.RevokedAt == null
                        && a.ValidFrom <= now
                        && (a.ValidUntil == null || a.ValidUntil > now))
            .OrderBy(a => a.ShowId).ThenBy(a => a.GateId)
            .ToListAsync(ct);

    /// <summary>
    /// Cấp phân công. Nếu đã có phân công còn hiệu lực cho đúng (staff, show, gate) thì trả về
    /// dòng cũ — cấp lại là thao tác idempotent, không nhân bản quyền.
    /// </summary>
    public async Task<CheckInAssignment> GrantAsync(AssignmentGrantRequest request, DateTime now, CancellationToken ct)
    {
        var existing = await db.Assignments
            .Where(a => a.StaffUserId == request.StaffUserId
                        && a.ShowId == request.ShowId
                        && a.GateId == request.GateId
                        && a.RevokedAt == null)
            .SingleOrDefaultAsync(ct);

        if (existing is not null)
        {
            existing.Permission = request.Permission;
            existing.OrganizationId = request.OrganizationId;
            existing.ValidFrom = request.ValidFrom;
            existing.ValidUntil = request.ValidUntil;
            existing.GrantedBy = request.GrantedBy;
            existing.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return existing;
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
    /// </summary>
    public async Task<CheckInAssignment?> RevokeAsync(
        Guid assignmentId, DateTime now, CancellationToken ct)
    {
        var assignment = await db.Assignments.SingleOrDefaultAsync(x => x.Id == assignmentId, ct);
        if (assignment is null) return null;
        if (assignment.RevokedAt is null)
        {
            assignment.RevokedAt = now;
            assignment.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return assignment;
    }
}
