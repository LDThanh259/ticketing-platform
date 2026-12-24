using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Admission.Application.Qr;

namespace Ticketing.Admission.Application;

/// <summary>Kết quả một lần quét vé, theo đúng mã trạng thái D1 đã chốt.</summary>
public enum CheckInResultCode
{
    /// <summary>Vé hợp lệ, chưa quét lần nào → 200.</summary>
    Accepted = 0,

    /// <summary>Cùng Idempotency-Key và cùng payload → trả lại response gốc.</summary>
    Replayed = 1,

    /// <summary>Vé đã có check-in Accepted (khác key) → 409 kèm <c>firstCheckedInAt</c>.</summary>
    AlreadyUsed = 2,

    /// <summary>Vé đã bị thu hồi → 409.</summary>
    Revoked = 3,

    /// <summary>Vé thuộc show khác với show trong request → 422.</summary>
    WrongShow = 4,

    /// <summary>Token QR không hợp lệ (sai chữ ký, kid lạ, malform) → 422.</summary>
    InvalidToken = 5,

    /// <summary>Token QR đã hết hạn → 422.</summary>
    ExpiredToken = 6,

    /// <summary>Cùng key nhưng payload khác → 409 <c>IDEMPOTENCY_KEY_REUSED</c>.</summary>
    IdempotencyKeyReused = 7,

    /// <summary>Request khác đang xử lý cùng key → 409 kèm <c>Retry-After</c>.</summary>
    IdempotencyInProgress = 8,

    /// <summary>Thiếu hoặc sai định dạng <c>Idempotency-Key</c> / thiếu trường bắt buộc → 400.</summary>
    ValidationError = 9,

    /// <summary>Chưa đăng nhập → 401 (D1: 401 chỉ dành cho staff auth).</summary>
    Unauthenticated = 10,

    /// <summary>Không có quyền / chưa được gán show+gate → 403.</summary>
    Forbidden = 11,

    /// <summary>
    /// Không xác minh được chữ ký vì khóa công cố chưa dùng được (thiếu key, nhiều key Active,
    /// PEM hỏng) → 503. Đây là lỗi CẤU HÌNH, không phải kết luận về vé: không được ghi
    /// "denied" vào bản ghi idempotency, nếu không một lần cấu hình hỏng sẽ khóa vĩnh viễn
    /// <c>Idempotency-Key</c> của lần quét đó (D6: fail-closed nhưng phải phục hồi được).
    /// </summary>
    QrKeysUnavailable = 12,

    /// <summary>Show đã bị huỷ; không cho nhận vé tại cổng.</summary>
    ShowCancelled = 13,

    /// <summary>Check-in thủ công: không có vé này → 404.</summary>
    TicketNotFound = 14
}

/// <summary>Body response trả về cho scanner khi vé được nhận.</summary>
/// <param name="TicketId">Vé đã quét.</param>
/// <param name="ShowId">Show của vé.</param>
/// <param name="GateId">Cổng đã quét.</param>
/// <param name="SeatLabel">Snapshot ghế (D9); null nghĩa là vé không có snapshot, KHÔNG phải GA.</param>
/// <param name="SectionId">Section của ghế; null cùng lý do trên.</param>
/// <param name="CheckedInAt">Thời điểm nhận vé (lấy từ DB clock).</param>
/// <param name="Result">Mã kết quả ổn định để client không phải đoán qua HTTP status.</param>
public sealed record CheckInResponse(
    Guid TicketId,
    Guid ShowId,
    Guid GateId,
    string? SeatLabel,
    Guid? SectionId,
    DateTime CheckedInAt,
    string Result,
    string? EventName = null,
    DateTime? ShowStartAt = null,
    string? VenueName = null);

/// <summary>Yêu cầu quét vé đúng theo D1: <c>{ showId, qrToken, gateId }</c>.</summary>
public sealed record CheckInRequest(Guid ShowId, string QrToken, Guid GateId);

/// <summary>
/// Điểm vào của một lần quét vé (ADMISSION-002).
///
/// <para><b>Thứ tự kiểm tra là có chủ đích:</b> input → assignment (D8) → idempotency (D1) →
/// chữ ký QR (D5) → trạng thái vé dưới KHOÁ (D11) → ghi. Kiểm tra rẻ và không lộ thông tin
/// trước; kiểm tra đắt và cần khoá sau. Không đổi thứ tự này để "tối ưu": staff chưa được
/// gán mà biết trước vé nào còn hiệu lực là một dạng rò dữ liệu.</para>
///
/// <para><b>Cổng phải có thật và thuộc đúng show.</b> <c>gateId</c> từ client là dữ liệu đầu
/// vào, không phải sự thật: một UUID đúng hình thức vẫn có thể là cổng không tồn tại, cổng của
/// show khác, hoặc cổng đã đóng. Cả ba đều dẫn tới cùng một kết luận 403
/// <c>CHECKIN_FORBIDDEN</c> — dùng chung mã với "chưa được phân công" để không dò ra được cổng
/// nào tồn tại. Không thêm mã lỗi mới: D1 đã chốt bộ mã này và client đã xử lý.</para>
///
/// <para><b>Serialize với thu hồi vé (D11).</b> Trạng thái vé đọc bằng
/// <see cref="ITicketStateGuard"/> TRONG cùng transaction ghi check-in, nên "đang quét" và
/// "đang hoàn tiền" không thể cùng thắng. Không có read-then-write ở đây.</para>
///
/// <para><b>Không log token.</b> Không token, không chữ ký, không PII trong log; chỉ id vé,
/// id show/cổng, mã kết quả và correlation id.</para>
/// </summary>
public sealed class CheckInService(
    AdmissionDbContext db,
    ICrossModuleUnitOfWork uow,
    ITicketStateGuard ticketGuard,
    ITicketQrKeyProvider keys,
    ICatalogShowScheduleReader showSchedule,
    IOptions<AdmissionQrOptions> qrOptions,
    CheckInAuthorizationService authorization,
    CheckInIdempotencyStore idempotency,
    TimeProvider timeProvider,
    ILogger<CheckInService> logger)
{
    /// <summary>Ngưỡng hợp lệ của header <c>Idempotency-Key</c>.</summary>
    public const int MaxIdempotencyKeyLength = 200;

    public async Task<CheckInOutcomeResult> ExecuteAsync(
        CheckInRequest request, string? idempotencyKey, Guid staffUserId, string? correlationId,
        CancellationToken ct)
    {
        if (request.ShowId == Guid.Empty || request.GateId == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.QrToken))
            return CheckInOutcomeResult.Validation("showId, gateId and qrToken are required.");

        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return CheckInOutcomeResult.Validation("Idempotency-Key header is required.");
        if (idempotencyKey.Length > MaxIdempotencyKeyLength)
            return CheckInOutcomeResult.Validation("Idempotency-Key is too long.");

        var fingerprint = CheckInIdempotencyStore.Fingerprint(
            request.ShowId, request.GateId, request.QrToken);

        await using var unit = uow;
        var dbNow = await unit.BeginAsync(ct);

        // Enlist TRƯỚC khi kiểm tra assignment: nhờ vậy cả lần kiểm tra quyền lẫn lần ghi đều
        // chạy trên MỘT connection của unit of work. Ở giờ cao điểm (100 máy quét đồng thời),
        // mỗi request một connection là khác biệt giữa "chạy được" và "hết connection".
        unit.Enlist(db);

        // 1) Cổng + assignment (D8) — đọc DB ở mỗi request, không tin claim. Vẫn là bước kiểm
        // tra đầu tiên về mặt nghiệp vụ: chưa chạm vào bất kỳ dữ liệu vé nào.
        //
        // Cổng kiểm TRƯỚC assignment vì lý do khác: đây là kiểm tra về tính hợp lệ của request
        // (cổng này có thật, có thuộc show này, còn mở không), còn assignment là kiểm tra về
        // NGƯỜI gọi. Trùng kết quả, cùng mã lỗi — nhưng tách ra để "cổng bị đóng" không bị
        // chẩn đoán nhầm thành "nhân viên chưa được gán" khi support đọc log.
        //
        // Khoá ở mức CHIA SẺ (FOR SHARE) trong chính transaction này, không chỉ đọc: đọc
        // không khoá thì lệnh vô hiệu hoá cổng có thể commit ngay sau lần đọc và trước lúc
        // lượt quét này commit, tức vẫn nhận vé sau khi cổng đã đóng. Khoá chia sẻ không làm
        // các máy quét cùng cổng dồn hàng đợi, nhưng chặn UPDATE của lệnh vô hiệu hoá — xem
        // GateRowLock. Nhờ vậy "cổng đã đóng" là một mốc thời gian xác định.
        var lockedGate = await GateRowLock.LockAsync(unit, request.ShowId, request.GateId, ct);
        if (lockedGate is null)
        {
            await unit.RollbackAsync(ct);
            return CheckInOutcomeResult.Forbidden();
        }

        if (!string.Equals(lockedGate.Status, GateStatus.Active.ToString(), StringComparison.Ordinal))
        {
            await unit.RollbackAsync(ct);
            return CheckInOutcomeResult.Forbidden();
        }

        if (await authorization.AuthorizeAsync(request.ShowId, request.GateId, dbNow, ct)
            != CheckInAuthorization.Allowed)
        {
            await unit.RollbackAsync(ct);
            return CheckInOutcomeResult.Forbidden();
        }

        var schedule = await showSchedule.GetScheduleAsync(request.ShowId, ct);
        if (schedule is null)
        {
            await unit.RollbackAsync(ct);
            return CheckInOutcomeResult.Forbidden();
        }
        if (schedule.IsCancelled)
        {
            await unit.RollbackAsync(ct);
            return CheckInOutcomeResult.ShowCancelled();
        }

        // 2) Idempotency (D1) — trong CÙNG transaction với lần ghi check-in.
        var reservation = await idempotency.TryBeginAsync(
            staffUserId, request.ShowId, idempotencyKey, fingerprint, dbNow, ct);

        switch (reservation.Outcome)
        {
            case IdempotencyOutcome.Replay when !reservation.FingerprintMatches:
                await unit.RollbackAsync(ct);
                return CheckInOutcomeResult.IdempotencyKeyReused();

            case IdempotencyOutcome.Replay:
                await unit.RollbackAsync(ct);
                return CheckInOutcomeResult.Replay(
                    reservation.StatusCode ?? StatusCodes.Status200OK, reservation.ResponseBody!);

            case IdempotencyOutcome.InProgress:
                await unit.RollbackAsync(ct);
                return CheckInOutcomeResult.IdempotencyInProgress();
        }

        // 3) Chữ ký QR (D5/D6) — verifier chỉ có public key, không bao giờ có private key.
        //
        // Fail-closed nhưng PHỤC HỌI ĐƯỢC: key ring hỏng cấu hình thì không thể kết luận gì về vé,
        // nên rollback để nhả reservation và trả 503. Ghi kết quả "denied" vào bản ghi
        // idempotency ở đây sẽ biến một lỗi vận hành thành vé bị từ chối vĩnh viễn — client
        // thử lại cùng key sẽ nhận lại đúng kết quả từ chối đó sau khi cấu hình đã sửa.
        IReadOnlyList<TicketQrPublicKey> verificationKeys;
        try
        {
            verificationKeys = await keys.GetVerificationKeysAsync(ct);
        }
        catch (Exception ex) when (ex is TicketQrKeyUnavailableException or InvalidOperationException)
        {
            await unit.RollbackAsync(ct);
            logger.LogError(ex,
                "QR verification keys unavailable for check-in (show={ShowId} gate={GateId} staff={StaffId} corr={CorrelationId}); scan denied and reservation rolled back.",
                request.ShowId, request.GateId, staffUserId, correlationId);
            return CheckInOutcomeResult.QrKeysUnavailable();
        }

        var verification = TicketQrVerifier.Verify(
            request.QrToken,
            verificationKeys,
            qrOptions.Value.Issuer,
            qrOptions.Value.Audience,
            timeProvider.GetUtcNow(),
            TimeSpan.FromSeconds(qrOptions.Value.ClockSkewSeconds));

        if (verification.Outcome != TicketQrVerificationOutcome.Valid)
        {
            var result = verification.Outcome == TicketQrVerificationOutcome.Expired
                ? CheckInOutcomeResult.ExpiredToken()
                : CheckInOutcomeResult.InvalidToken(verification.Outcome);
            await CompleteAsync(unit, reservation.RecordId, result, dbNow, ct);
            await unit.CommitAsync(ct);
            LogDenied(staffUserId, request, result.Code, correlationId);
            return result;
        }

        var payload = verification.Payload!;
        if (!Guid.TryParse(payload.TicketId, out var ticketId))
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.Malformed), ct);

        // 4) Trạng thái vé dưới KHOÁ (D11) — cùng điểm serialize với lệnh thu hồi của Ticketing.
        var snapshot = await ticketGuard.LockAsync(unit, ticketId, ct);
        if (snapshot is null)
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.Malformed) with { VerifiedTicketId = ticketId }, ct);

        if (snapshot.ShowId != request.ShowId)
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.WrongShow() with { VerifiedTicketId = ticketId }, ct);

        if (snapshot.State == TicketState.Revoked)
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.Revoked() with { VerifiedTicketId = ticketId }, ct);

        if (snapshot.TokenVersion != payload.TokenVersion)
        {
            // Vé đã bị thu hồi rồi phát hành lại (tokenVersion tăng) nhưng token này là bản cũ:
            // coi như không còn hiệu lực, KHÔNG đoán theo trạng thái hiện tại.
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.InvalidToken(TicketQrVerificationOutcome.BadSignature) with { VerifiedTicketId = ticketId }, ct);
        }

        // 5) Đã quét chưa — unique(TicketId) vẫn là hàng rào cuối nếu có race.
        var firstCheckedInAt = await db.CheckIns.AsNoTracking()
            .Where(c => c.TicketId == ticketId)
            .Select(c => (DateTime?)c.CheckedInAt)
            .SingleOrDefaultAsync(ct);

        if (firstCheckedInAt is DateTime usedAt)
        {
            // Khác Idempotency-Key nhưng vé đã vào cổng: AlreadyUsed + mốc thời gian gốc.
            return await DenyAsync(unit, reservation.RecordId, staffUserId, request, correlationId, dbNow,
                CheckInOutcomeResult.AlreadyUsed(usedAt) with { VerifiedTicketId = ticketId }, ct);
        }

        var checkIn = new CheckIn
        {
            Id = Guid.NewGuid(),
            TicketId = ticketId,
            ShowId = request.ShowId,
            GateId = request.GateId,
            StaffUserId = staffUserId,
            // D9: chép snapshot từ vé để scanner hiển thị ngay tại cổng. Null = vé không có
            // snapshot, KHÔNG phải suy ra là GA. QR không chứa ghế.
            SeatLabel = snapshot.SeatLabel,
            SectionId = snapshot.SectionId,
            Outcome = CheckInOutcome.Accepted,
            CheckedInAt = dbNow,
            CorrelationId = correlationId
        };
        db.CheckIns.Add(checkIn);
        await db.SaveChangesAsync(ct);

        var accepted = CheckInOutcomeResult.Accepted(new CheckInResponse(
            ticketId, request.ShowId, request.GateId,
            snapshot.SeatLabel, snapshot.SectionId, dbNow, "accepted",
            snapshot.EventName, snapshot.ShowStartAt, snapshot.VenueName));
        await CompleteAsync(unit, reservation.RecordId, accepted, dbNow, ct);
        await unit.CommitAsync(ct);

        logger.LogInformation(
            "AUDIT check-in accepted: ticket={TicketId} show={ShowId} gate={GateId} staff={StaffId} at={At:O} corr={CorrelationId}",
            ticketId, request.ShowId, request.GateId, staffUserId, dbNow, correlationId);

        return accepted with { VerifiedTicketId = ticketId };
    }

    /// <summary>
    /// Nhánh từ chối: ghi kết quả vào bản ghi idempotency, commit rồi audit. Commit ở đây là
    /// chủ ý — lỗi nghiệp vụ là KẾT QUẢ của request, không phải sự cố; retry cùng key phải nhận
    /// lại đúng lỗi đó thay vì quét lại (quét lại lúc này chỉ tốn thêm một vòng khoá).
    /// </summary>
    private async Task<CheckInOutcomeResult> DenyAsync(
        ICrossModuleUnitOfWork unit, Guid recordId, Guid staffId, CheckInRequest request,
        string? correlationId, DateTime dbNow, CheckInOutcomeResult result, CancellationToken ct)
    {
        await CompleteAsync(unit, recordId, result, dbNow, ct);
        await unit.CommitAsync(ct);
        LogDenied(staffId, request, result.Code, correlationId);
        return result;
    }

    private Task CompleteAsync(
        ICrossModuleUnitOfWork unit, Guid recordId, CheckInOutcomeResult result, DateTime dbNow,
        CancellationToken ct)
    {
        // Ghi kết quả vào bản ghi idempotency TRONG cùng transaction với lần ghi check-in:
        // retry cùng key trả lại đúng response này, kể cả khi nó là lỗi nghiệp vụ.
        var (status, body) = result.ToStatusAndBody();
        return idempotency.CompleteAsync(recordId, status, body, dbNow, ct);
    }

    private void LogDenied(Guid staffId, CheckInRequest request, CheckInResultCode code, string? correlationId) =>
        // KHÔNG log token, chữ ký hay PII — chỉ mã kết quả và id đã chuẩn hoá.
        logger.LogInformation(
            "AUDIT check-in denied: code={Code} show={ShowId} gate={GateId} staff={StaffId} corr={CorrelationId}",
            code, request.ShowId, request.GateId, staffId, correlationId);
}

/// <summary>Kết quả nội bộ của <see cref="CheckInService"/> kèm HTTP status và body.</summary>
public sealed record CheckInOutcomeResult(CheckInResultCode Code, int Status, object? Body)
{
    /// <summary>Ticket identifier only when QR signature verification succeeded.</summary>
    public Guid? VerifiedTicketId { get; init; }

    public static CheckInOutcomeResult Validation(string detail) =>
        new(CheckInResultCode.ValidationError, StatusCodes.Status400BadRequest,
            new { error = "ValidationError", errorCode = "VALIDATION_ERROR", detail });

    public static CheckInOutcomeResult Forbidden() =>
        new(CheckInResultCode.Forbidden, StatusCodes.Status403Forbidden,
            new { error = "Forbidden", errorCode = "CHECKIN_FORBIDDEN" });

    public static CheckInOutcomeResult IdempotencyKeyReused() =>
        new(CheckInResultCode.IdempotencyKeyReused, StatusCodes.Status409Conflict,
            new { error = "Conflict", errorCode = "IDEMPOTENCY_KEY_REUSED" });

    public static CheckInOutcomeResult IdempotencyInProgress() =>
        new(CheckInResultCode.IdempotencyInProgress, StatusCodes.Status409Conflict,
            new { error = "Conflict", errorCode = "IDEMPOTENCY_IN_PROGRESS" });

    public static CheckInOutcomeResult InvalidToken(TicketQrVerificationOutcome outcome) =>
        new(CheckInResultCode.InvalidToken, StatusCodes.Status422UnprocessableEntity,
            new { error = "ValidationError", errorCode = "INVALID_TOKEN", reason = outcome.ToString() });

    public static CheckInOutcomeResult ExpiredToken() =>
        new(CheckInResultCode.ExpiredToken, StatusCodes.Status422UnprocessableEntity,
            new { error = "ValidationError", errorCode = "EXPIRED_TOKEN" });

    public static CheckInOutcomeResult Revoked() =>
        new(CheckInResultCode.Revoked, StatusCodes.Status409Conflict,
            new { error = "Conflict", errorCode = "TICKET_REVOKED" });

    public static CheckInOutcomeResult ShowCancelled() =>
        new(CheckInResultCode.ShowCancelled, StatusCodes.Status409Conflict,
            new { error = "Conflict", errorCode = "SHOW_CANCELLED" });

    public static CheckInOutcomeResult TicketNotFound() =>
        new(CheckInResultCode.TicketNotFound, StatusCodes.Status404NotFound,
            new { error = "NotFound", errorCode = "TICKET_NOT_FOUND" });

    public static CheckInOutcomeResult WrongShow() =>
        new(CheckInResultCode.WrongShow, StatusCodes.Status422UnprocessableEntity,
            new { error = "ValidationError", errorCode = "WRONG_SHOW" });

    public static CheckInOutcomeResult AlreadyUsed(DateTime firstCheckedInAt) =>
        new(CheckInResultCode.AlreadyUsed, StatusCodes.Status409Conflict,
            new
            {
                error = "Conflict",
                errorCode = "TICKET_ALREADY_USED",
                // D1: kèm mốc thời gian, KHÔNG kèm PII (tên/email của người quét trước).
                firstCheckedInAt
            });

    /// <summary>
    /// D6 fail-closed: không có public key dùng được ⇒ không xác minh được ⇒ không cho vào.
    /// Body không nói "vé sai" vì điều đó chưa được biết; nó nói đúng sự thật là dịch vụ
    /// chưa sẵn sàng, để nhân viên cổng biết cần gọi ai thay vì đuổi khách.
    /// </summary>
    public static CheckInOutcomeResult QrKeysUnavailable() =>
        new(CheckInResultCode.QrKeysUnavailable, StatusCodes.Status503ServiceUnavailable,
            new { error = "ServiceUnavailable", errorCode = "QR_KEYS_UNAVAILABLE" });

    public static CheckInOutcomeResult Accepted(CheckInResponse response) =>
        new(CheckInResultCode.Accepted, StatusCodes.Status200OK, response);

    public static CheckInOutcomeResult Replay(int status, string body) =>
        new(CheckInResultCode.Replayed, status, JsonSerializer.Deserialize<JsonElement>(body));

    /// <summary>Cặp (status, body) để lưu vào bản ghi idempotency và trả về cho client.</summary>
    public (int Status, string Body) ToStatusAndBody() =>
        (Status, JsonSerializer.Serialize(Body, AdmissionJson.Options));
}

/// <summary>Tuỳ chọn JSON dùng chung cho response check-in (camelCase, bỏ null).</summary>
internal static class AdmissionJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
