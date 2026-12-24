using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>Vé vừa được Ban tổ chức check-in thủ công.</summary>
public sealed record ManualCheckInResponse(
    Guid TicketId,
    Guid ShowId,
    string? SeatLabel,
    DateTime CheckedInAt,
    string Method,
    string Result);

/// <summary>
/// Check-in thủ công của Ban tổ chức: nhận một vé theo <c>ticketId</c>, không cần QR.
///
/// <para><b>Cùng hàng rào với quét QR.</b> Trạng thái vé đọc dưới khoá của
/// <see cref="ITicketStateGuard"/> trong cùng transaction ghi check-in, nên check-in thủ công và
/// thu hồi vé (hoàn tiền) không cùng thắng được; unique index trên <c>check_ins.TicketId</c> chặn
/// hai lượt nhận vé, dù lượt kia là QR, offline hay thủ công. Sau khi vé được nhận ở đây, máy quét
/// trả <c>TICKET_ALREADY_USED</c>.</para>
///
/// <para><b>Quyền không kiểm ở đây.</b> Module không biết organizer/organization: caller ở API host
/// đã xác minh sự kiện thuộc tổ chức hiện tại và người gọi có <c>admission.checkin.manual</c>, rồi
/// mới truyền xuống <c>showId</c>. Service chỉ bảo đảm vé thuộc đúng suất đó.</para>
///
/// <para>Không có QR nên không có Idempotency-Key: bấm hai lần thì lần sau nhận
/// <c>TICKET_ALREADY_USED</c> kèm mốc của lần đầu, không sinh dòng thứ hai.</para>
/// </summary>
public sealed class ManualCheckInService(
    AdmissionDbContext db,
    ICrossModuleUnitOfWork uow,
    ITicketStateGuard ticketGuard,
    ICatalogShowScheduleReader showSchedule,
    ILogger<ManualCheckInService> logger)
{
    public async Task<CheckInOutcomeResult> ExecuteAsync(
        Guid showId, Guid ticketId, Guid operatorUserId, string? correlationId, CancellationToken ct)
    {
        if (showId == Guid.Empty || ticketId == Guid.Empty)
            return CheckInOutcomeResult.Validation("showId and ticketId are required.");

        var schedule = await showSchedule.GetScheduleAsync(showId, ct);
        if (schedule is null) return CheckInOutcomeResult.TicketNotFound();
        if (schedule.IsCancelled) return Denied(CheckInOutcomeResult.ShowCancelled(), showId, ticketId, operatorUserId, correlationId);

        await using var unit = uow;
        var dbNow = await unit.BeginAsync(ct);
        unit.Enlist(db);

        var snapshot = await ticketGuard.LockAsync(unit, ticketId, ct);
        // Vé của suất khác trả cùng 404 như vé không tồn tại: không dò được vé ngoài phạm vi.
        if (snapshot is null || snapshot.ShowId != showId)
        {
            await unit.RollbackAsync(ct);
            return Denied(CheckInOutcomeResult.TicketNotFound(), showId, ticketId, operatorUserId, correlationId);
        }

        if (snapshot.State == TicketState.Revoked)
        {
            await unit.RollbackAsync(ct);
            return Denied(CheckInOutcomeResult.Revoked() with { VerifiedTicketId = ticketId },
                showId, ticketId, operatorUserId, correlationId);
        }

        var firstCheckedInAt = await db.CheckIns.AsNoTracking()
            .Where(c => c.TicketId == ticketId)
            .Select(c => (DateTime?)c.CheckedInAt)
            .SingleOrDefaultAsync(ct);
        if (firstCheckedInAt is DateTime usedAt)
        {
            await unit.RollbackAsync(ct);
            return Denied(CheckInOutcomeResult.AlreadyUsed(DateTime.SpecifyKind(usedAt, DateTimeKind.Utc)) with { VerifiedTicketId = ticketId },
                showId, ticketId, operatorUserId, correlationId);
        }

        db.CheckIns.Add(new CheckIn
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            ShowId = showId,
            GateId = null,
            Method = CheckInMethod.Manual,
            StaffUserId = operatorUserId,
            SeatLabel = snapshot.SeatLabel,
            SectionId = snapshot.SectionId,
            Outcome = CheckInOutcome.Accepted,
            CheckedInAt = dbNow,
            CorrelationId = correlationId
        });

        // Không cần bắt unique violation: QR, offline và thủ công đều khoá dòng vé trước khi
        // kiểm tra check-in, nên lần đọc ở trên đã là kết luận. Unique(TicketId) vẫn là hàng rào
        // cuối nếu có đường ghi mới quên khoá.
        await db.SaveChangesAsync(ct);
        await unit.CommitAsync(ct);

        logger.LogInformation(
            "AUDIT check-in accepted: method=Manual ticket={TicketId} show={ShowId} operator={OperatorId} at={At:O} corr={CorrelationId}",
            ticketId, showId, operatorUserId, dbNow, correlationId);

        var checkedInAt = DateTime.SpecifyKind(dbNow, DateTimeKind.Utc);
        return new CheckInOutcomeResult(CheckInResultCode.Accepted, StatusCodes.Status200OK,
            new ManualCheckInResponse(ticketId, showId, snapshot.SeatLabel, checkedInAt,
                nameof(CheckInMethod.Manual), "accepted"))
        {
            VerifiedTicketId = ticketId
        };
    }

    private CheckInOutcomeResult Denied(
        CheckInOutcomeResult result, Guid showId, Guid ticketId, Guid operatorUserId, string? correlationId)
    {
        logger.LogInformation(
            "AUDIT check-in denied: method=Manual code={Code} ticket={TicketId} show={ShowId} operator={OperatorId} corr={CorrelationId}",
            result.Code, ticketId, showId, operatorUserId, correlationId);
        return result;
    }
}
