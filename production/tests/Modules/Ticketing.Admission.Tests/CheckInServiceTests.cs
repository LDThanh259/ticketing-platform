using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Admission.Application;
using Ticketing.Admission.Application.Qr;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Admission.Observability;
using Ticketing.Admission.Tests;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Application.Qr;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Prompt 9 — check-in online trên PostgreSQL thật, đi qua ĐÚNG đường sản xuất: verifier QR
/// thật, key thật, guard của Ticketing thật và lệnh thu hồi vé thật.
///
/// <para>Không mock reader trạng thái vé: test race giữa quét vé và hoàn tiền chỉ có giá trị nếu
/// phía thu hồi chạy đúng code Ticketing đang chạy.</para>
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class CheckInServiceTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    private const string Issuer = "urn:ticketing-platform:qr:test";
    private const string Audience = "urn:ticketing-platform:admission:test";

    private TestKeyRing _keys = null!;

    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ------------------------------------------------------------------
    // Kịch bản được chấp nhận
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task ValidTicket_IsAcceptedAndReturnsTheSeatSnapshot()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync(seatLabel: "B-3");
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, tokenVersion: 1);

        var result = await ScanAsync(staff, showId, gateId, token, NewKey());

        Assert.Equal(CheckInResultCode.Accepted, result.Code);
        var response = Assert.IsType<CheckInResponse>(result.Body);
        Assert.Equal(ticket, response.TicketId);
        // D1: response phải có snapshot ghế để scanner hiển thị. Ghế KHÔNG nằm trong QR.
        Assert.Equal("B-3", response.SeatLabel);
        Assert.Equal("accepted", response.Result);

        await using var db = fixture.CreateAdmissionDb();
        var stored = await db.CheckIns.AsNoTracking().SingleAsync();
        Assert.Equal("B-3", stored.SeatLabel);
        Assert.Equal(staff, stored.StaffUserId);
    }

    [AdmissionPostgresFact]
    public async Task GaTicket_HasNullSeat_AndIsStillAccepted()
    {
        // Vé GA: seatLabel null. Phải chấp nhận bình thường, và KHÔNG suy ra ghế từ null.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync(seatLabel: null);
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Accepted, result.Code);
        var response = Assert.IsType<CheckInResponse>(result.Body);
        Assert.Null(response.SeatLabel);
        Assert.Null(response.SectionId);
    }

    [AdmissionPostgresFact]
    public async Task AlreadyUsed_Returns409WithTheFirstCheckedInAt_AndNoPersonalData()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);

        var first = await ScanAsync(staff, showId, gateId, token, NewKey());
        // Khác Idempotency-Key: phải là AlreadyUsed chứ không phải Accepted lần hai.
        var second = await ScanAsync(staff, showId, gateId, token, NewKey());

        Assert.Equal(CheckInResultCode.Accepted, first.Code);
        Assert.Equal(CheckInResultCode.AlreadyUsed, second.Code);
        Assert.Equal(409, second.Status);
        var json = System.Text.Json.JsonSerializer.Serialize(second.Body);
        Assert.Contains("firstCheckedInAt", json, StringComparison.Ordinal);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ticket@", json, StringComparison.OrdinalIgnoreCase);
    }

    [AdmissionPostgresFact]
    public async Task SameKeyAndSamePayload_ReplaysTheOriginalResponse()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);
        const string key = "scanner-key-1";

        var first = await ScanAsync(staff, showId, gateId, token, key);
        var second = await ScanAsync(staff, showId, gateId, token, key);

        Assert.Equal(CheckInResultCode.Accepted, first.Code);
        Assert.Equal(CheckInResultCode.Replayed, second.Code);
        var replayed = Assert.IsType<System.Text.Json.JsonElement>(second.Body);
        Assert.Equal(ticket, replayed.GetProperty("ticketId").GetGuid());

        // Replay KHÔNG được tạo thêm dòng check-in.
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(1, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task SameKeyButDifferentPayload_Is409IdempotencyKeyReused()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var (otherTicketId, _, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        const string key = "scanner-key-2";

        await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), key);
        var reused = await ScanAsync(staff, showId, gateId, SignToken(otherTicketId, showId, 1), key);

        Assert.Equal(CheckInResultCode.IdempotencyKeyReused, reused.Code);
        Assert.Equal(409, reused.Status);
        var json = System.Text.Json.JsonSerializer.Serialize(reused.Body);
        Assert.Contains("IDEMPOTENCY_KEY_REUSED", json, StringComparison.Ordinal);
    }

    [AdmissionPostgresFact]
    public async Task MissingIdempotencyKey_Is400()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), key: null);

        Assert.Equal(CheckInResultCode.ValidationError, result.Code);
        Assert.Equal(400, result.Status);
    }

    [AdmissionPostgresFact]
    public async Task ExpiredToken_Is422()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        // Token hết hạn: ký với exp nằm trong quá khứ.
        var expired = Keys.Signer.Sign(ticket, showId, 1, DateTimeOffset.UtcNow.AddHours(-1)).Token;
        var result = await ScanAsync(staff, showId, gateId, expired, NewKey());

        Assert.Equal(CheckInResultCode.ExpiredToken, result.Code);
        Assert.Equal(422, result.Status);
    }

    [AdmissionPostgresFact]
    public async Task TamperedToken_Is422()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);
        var parts = token.Split('.');
        var forgedPayload = System.Text.Encoding.UTF8.GetString(Base64UrlDecode(parts[1]))
            .Replace("\"tokenVersion\":1", "\"tokenVersion\":7");
        var forged = $"{parts[0]}.{Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(forgedPayload))}.{parts[2]}";

        var result = await ScanAsync(staff, showId, gateId, forged, NewKey());

        Assert.Equal(CheckInResultCode.InvalidToken, result.Code);
        Assert.Equal(422, result.Status);
    }

    [AdmissionPostgresFact]
    public async Task TokenSignedByAnotherKey_Is422()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        // Token ký bằng key KHÔNG nằm trong key ring của hệ thống.
        var stranger = new TestKeyRing();
        var strangerToken = stranger.Signer.Sign(
            ticket, showId, 1, DateTimeOffset.UtcNow.AddHours(2)).Token;

        var result = await ScanAsync(staff, showId, gateId, strangerToken, NewKey());

        Assert.Equal(CheckInResultCode.InvalidToken, result.Code);
    }

    [AdmissionPostgresFact]
    public async Task WrongShow_Is422AndWritesNoCheckIn()
    {
        var (ticket, ticketShowId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var scanShow = Guid.NewGuid();                 // staff được gán ở show khác
        await GrantAssignmentAsync(staff, scanShow, gateId);

        var result = await ScanAsync(staff, scanShow, gateId, SignToken(ticket, ticketShowId, 1), NewKey());

        Assert.Equal(CheckInResultCode.WrongShow, result.Code);
        Assert.Equal(422, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    /// <summary>
    /// Ca bị rút ngắn sau khi đã phát gói (hạn nhân sự đổi): tải lại phải ra gói mới theo hạn mới,
    /// không trả lại gói cũ dù danh sách vé không đổi. Ca không đổi thì vẫn dùng lại gói cũ.
    /// </summary>
    [AdmissionPostgresFact]
    public async Task OfflineBundle_IsReissued_WhenShiftWasShortened()
    {
        var (_, showId, _) = await SeedIssuedTicketAsync(seatLabel: "D-1");
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        var assignmentId = await GrantAssignmentAsync(staff, showId, gateId);
        var first = await CreateOfflineBundleAsync(staff, showId, gateId);
        Assert.Equal(first.BundleId, (await CreateOfflineBundleAsync(staff, showId, gateId)).BundleId);

        var shortened = DateTime.UtcNow.AddHours(2);
        await using (var db = fixture.CreateAdmissionDb())
        {
            var row = await db.Assignments.SingleAsync(a => a.Id == assignmentId);
            row.ValidUntil = shortened;
            await db.SaveChangesAsync();
        }

        var reissued = await CreateOfflineBundleAsync(staff, showId, gateId);
        Assert.NotEqual(first.BundleId, reissued.BundleId);
        Assert.Equal(shortened, reissued.ExpiresAt, TimeSpan.FromMilliseconds(1));
    }

    [AdmissionPostgresFact]
    public async Task OfflineSync_ReconcilesOutOfOrderArrivalToEarliestScannedEvent()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync(seatLabel: "C-8");
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var bundle = await CreateOfflineBundleAsync(staff, showId, gateId);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var token = SignToken(ticket, showId, 1);
        var firstScannedAt = new DateTimeOffset(bundle.IssuedAt.AddMinutes(6), TimeSpan.Zero);
        var secondScannedAt = new DateTimeOffset(bundle.IssuedAt.AddMinutes(5), TimeSpan.Zero);

        var first = await ProcessOfflineAsync(staff, bundle.BundleId,
            new OfflineQueuedScan(firstId, token, firstScannedAt), "device-a");
        var second = await ProcessOfflineAsync(staff, bundle.BundleId,
            new OfflineQueuedScan(secondId, token, secondScannedAt), "device-b");

        Assert.Equal("Accepted", first.Outcome);
        Assert.Equal("Accepted", second.Outcome);
        Assert.NotEqual(secondScannedAt.UtcDateTime, second.CheckedInAt);

        await using var db = fixture.CreateAdmissionDb();
        var checkIn = await db.CheckIns.AsNoTracking().SingleAsync(x => x.TicketId == ticket);
        Assert.Equal(secondId, checkIn.SourceEventId);
        Assert.Equal(second.CheckedInAt, checkIn.CheckedInAt);
        var firstEvent = await db.OfflineCheckInEvents.AsNoTracking().SingleAsync(x => x.Id == firstId);
        var secondEvent = await db.OfflineCheckInEvents.AsNoTracking().SingleAsync(x => x.Id == secondId);
        Assert.Equal("Conflict", firstEvent.Outcome);
        Assert.Equal("Accepted", secondEvent.Outcome);
        Assert.Equal(secondId, firstEvent.ConflictWithEventId);
        Assert.Null(secondEvent.ConflictWithEventId);
        Assert.Equal(checkIn.CheckedInAt, firstEvent.CheckedInAt);
        Assert.Equal(checkIn.CheckedInAt, secondEvent.CheckedInAt);
    }

    [AdmissionPostgresFact]
    public async Task OfflineSync_AcceptsTicketRevokedAfterBundleAndWritesRefundFollowUpRecord()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var bundle = await CreateOfflineBundleAsync(staff, showId, gateId);
        await SetTicketStateAsync(ticket, TicketState.Revoked, 2);
        var eventId = Guid.NewGuid();

        var result = await ProcessOfflineAsync(staff, bundle.BundleId,
            new OfflineQueuedScan(eventId, SignToken(ticket, showId, 1),
                new DateTimeOffset(bundle.IssuedAt.AddMinutes(1), TimeSpan.Zero)), "device-forensics-only");

        Assert.Equal("Accepted", result.Outcome);
        Assert.Contains("ACCEPTED_OFFLINE_AFTER_TICKET_REVOCATION", result.Warnings!);
        await using var db = fixture.CreateAdmissionDb();
        var followUp = await db.OfflineRevokedAdmissions.AsNoTracking().SingleAsync(x => x.OfflineEventId == eventId);
        Assert.Equal(ticket, followUp.TicketId);
        Assert.Equal(staff, followUp.StaffUserId);
        Assert.NotNull(followUp.RevokedAt);
    }

    [AdmissionPostgresFact]
    public async Task OfflineSync_BadItemDoesNotAbortTheRestOfItsBatch_AndReplayIsIdempotent()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var bundle = await CreateOfflineBundleAsync(staff, showId, gateId);
        var good = new OfflineQueuedScan(Guid.NewGuid(), SignToken(ticket, showId, 1),
            new DateTimeOffset(bundle.IssuedAt.AddMinutes(1), TimeSpan.Zero));
        var bad = new OfflineQueuedScan(Guid.NewGuid(), "not-a-token",
            new DateTimeOffset(bundle.IssuedAt.AddMinutes(1), TimeSpan.Zero));
        await using var provider = BuildOfflineProcessorProvider();
        var sync = new OfflineCheckInSyncService(
            provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<OfflineCheckInSyncService>.Instance);

        var results = await sync.SyncAsync(staff,
            new OfflineCheckInSyncRequest(bundle.BundleId, [bad, good]), "untrusted-device-id", CancellationToken.None);
        var replay = await sync.SyncAsync(staff,
            new OfflineCheckInSyncRequest(bundle.BundleId, [good]), "untrusted-device-id", CancellationToken.None);

        Assert.Equal("Rejected", results[0].Outcome);
        Assert.Equal("Accepted", results[1].Outcome);
        Assert.Equal("Accepted", replay[0].Outcome);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Single(db.OfflineCheckInEvents.AsNoTracking());
        Assert.Single(db.CheckIns.AsNoTracking());
    }

    [AdmissionPostgresFact]
    public async Task CancelledShow_Is409AndWritesNoCheckIn()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey(),
            showCancelled: true);

        Assert.Equal(CheckInResultCode.ShowCancelled, result.Code);
        Assert.Equal(409, result.Status);
        Assert.Contains("SHOW_CANCELLED", JsonSerializer.Serialize(result.Body), StringComparison.Ordinal);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task ScanAttemptAudit_StoresFingerprintAndVerifiedTicketButNeverRawQr()
    {
        var ticketId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        const string rawQr = "eyJhbGciOiJFUzI1NiJ9.private-ticket-token.signature";
        await using var db = fixture.CreateAdmissionDb();
        using var metrics = new CheckInMetrics();
        var audit = new ScanAttemptAuditService(db, metrics, TimeProvider.System,
            NullLogger<ScanAttemptAuditService>.Instance);
        var result = CheckInOutcomeResult.Accepted(new CheckInResponse(
            ticketId, showId, gateId, "A-1", null, DateTime.UtcNow, "accepted"))
            with { VerifiedTicketId = ticketId };

        await audit.RecordAsync(new CheckInRequest(showId, rawQr, gateId), result,
            Guid.NewGuid(), "scanner-device-test", "192.0.2.10", "corr-test", CancellationToken.None);

        var attempt = await db.ScanAttempts.SingleAsync();
        Assert.Equal(ticketId, attempt.TicketId);
        Assert.Equal("Accepted", attempt.Outcome);
        Assert.Equal("scanner-device-test", attempt.DeviceId);
        Assert.Equal("192.0.2.10", attempt.ClientIp);
        Assert.NotEqual(rawQr, attempt.TokenFingerprint);
        Assert.Equal(64, attempt.TokenFingerprint.Length);
    }

    [AdmissionPostgresFact]
    public async Task RevokedTicket_Is409()
    {
        var (ticket, showId, orderId) = await SeedIssuedTicketAsync();
        var gateId = Guid.NewGuid();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        await RevokeAsync(orderId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Revoked, result.Code);
        Assert.Equal(409, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task TokenIssuedBeforeRevocation_IsRejectedBecauseTokenVersionMoved()
    {
        // Vé bị thu hồi (tokenVersion 1 -> 2) rồi phát hành lại (tokenVersion 2). Token cũ có
        // tokenVersion 1 nên phải bị từ chối dù chữ ký vẫn hợp lệ và trạng thái vé là Issued.
        var (ticket, showId, orderId) = await SeedIssuedTicketAsync();
        var gateId = Guid.NewGuid();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var staleToken = SignToken(ticket, showId, 1);

        await RevokeAsync(orderId);
        await SetTicketStateAsync(ticket, TicketState.Issued, tokenVersion: 2);

        var result = await ScanAsync(staff, showId, gateId, staleToken, NewKey());

        Assert.Equal(CheckInResultCode.InvalidToken, result.Code);
    }

    // ------------------------------------------------------------------
    // Prompt 8 — quyền staff
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task StaffWithoutAssignment_Is403()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();                    // không có assignment nào

        // Cổng CÓ THẬT và đang hoạt động: như vậy chỉ còn một lý do để bị chặn — chưa được
        // phân công. Nếu để cổng không tồn tại, test sẽ xanh vì nhánh kiểm cổng chứ không phải
        // nhánh kiểm assignment, tức không còn kiểm chứng điều tên test nói.
        await using (var seed = fixture.CreateAdmissionDb())
            await EnsureGateAsync(seed, showId, gateId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        Assert.Equal(403, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task StaffAssignedToAnotherShow_CannotScanThisShowsGate()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, Guid.NewGuid(), Guid.NewGuid());
        await using (var seed = fixture.CreateAdmissionDb())
            await EnsureGateAsync(seed, showId, gateId);

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        Assert.Equal(403, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task ScanAtAGateThatDoesNotExist_Is403_AndNothingIsWritten()
    {
        // UUID đúng hình thức KHÔNG phải bằng chứng. Sau khi có FK composite, DB không còn cho
        // tạo ra trạng thái "assignment trỏ tới cổng không tồn tại" — nên test xoá cả hai dòng
        // để đưa hệ thống về đúng trạng thái đó và chứng minh service vẫn từ chối.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        await using (var db = fixture.CreateAdmissionDb())
        {
            db.Gates.Remove(await db.Gates.SingleAsync(g => g.Id == gateId));
            db.Assignments.RemoveRange(await db.Assignments.ToListAsync());
            await db.SaveChangesAsync();
        }

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        Assert.Equal(403, result.Status);
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Empty(await verify.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task ScanAtADeactivatedGate_Is403_AndTheSameKeyStaysRetryable()
    {
        // Cổng đã đóng: staff vẫn còn assignment (chưa thu hồi) nhưng không được quét. Cùng
        // Idempotency-Key phải dùng lại được sau khi cổng mở lại — bản ghi idempotency
        // không được ghi "denied" cho một lỗi CẤU HÌNH/định hình, giống D6 với khóa QR.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);
        const string key = "key-deactivated-gate";

        await using (var db = fixture.CreateAdmissionDb())
            await new GateStore(db).SetStatusAsync(gateId, GateStatus.Inactive, Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);

        var denied = await ScanAsync(staff, showId, gateId, token, key);
        Assert.Equal(CheckInResultCode.Forbidden, denied.Code);

        await using (var db = fixture.CreateAdmissionDb())
            await new GateStore(db).SetStatusAsync(gateId, GateStatus.Active, Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);

        var accepted = await ScanAsync(staff, showId, gateId, token, key);
        Assert.Equal(CheckInResultCode.Accepted, accepted.Code);
    }

    [AdmissionPostgresFact]
    public async Task AScanArrivingWhileAGateIsBeingClosed_IsRejected_NotServedFromTheStaleStatus()
    {
        // Đây là phép thử quyết định của khoá trên dòng cổng, và nó phải TẤT ĐỊNH. Bản đầu
        // dựa vào Task.Delay và xanh cả khi bỏ khoá — tức không chứng minh gì.
        //
        // Ở đây xung đột khoá do chính test tạo ra, không nhờ may mắn về thứ tự chạy:
        //   1) Test khoá ĐỘC QUYỀN (FOR UPDATE) dòng cổng.
        //   2) Lệnh đóng cổng chạy nền → UPDATE của nó xếp hàng đợi sau khoá của test.
        //   3) Một lượt quét tới, xin khoá chia sẻ → xếp hàng sau lệnh đóng cổng.
        //   4) Test nhả khoá: lệnh đóng cổng chạy, commit, rồi lượt quét mới lấy được khoá.
        //
        // CÓ khoá: bước 3 phải chờ ⇒ lượt quét đọc trạng thái ĐÃ ĐÓNG ⇒ bị từ chối.
        // KHÔNG khoá: lượt quét đọc thẳng, thấy Active vì lệnh đóng cổng còn đang chờ ⇒
        // NHẬN vé sau khi cổng đã được yêu cầu đóng. Assertion "quét còn đang chờ" là chỗ
        // phân biệt, và nó không phụ thuộc thứ tự thread.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);

        // Khoá độc quyền do chính test giữ: nó làm lệnh đóng cổng phải xếp hàng, và không cần
        // may mắn về thứ tự chạy.
        await using var blocker = new NpgsqlConnection(fixture.TestConnectionString);
        await blocker.OpenAsync();
        await using var held = await blocker.BeginTransactionAsync();
        await using (var hold = new NpgsqlCommand(
            "SELECT \"Id\" FROM \"gates\" WHERE \"Id\" = @id FOR UPDATE", blocker, held))
        {
            hold.Parameters.AddWithValue("id", gateId);
            await hold.ExecuteNonQueryAsync();
        }

        // Đóng cổng: tới UPDATE thì phải xếp hàng sau khoá của test.
        var closing = Task.Run(async () =>
        {
            await using var db = fixture.CreateAdmissionDb();
            await new GateStore(db).SetStatusAsync(
                gateId, GateStatus.Inactive, Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        });

        // Chờ đúng lệnh đóng cổng treo, không phải "có khoá nào đang chờ".
        await WaitUntilWaitingAsync(sql => sql.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
                                           && sql.Contains("gates", StringComparison.OrdinalIgnoreCase),
            "Lệnh đóng cổng không treo trên khoá của test.");

        // Ký token TRƯỚC: lượt quét phải chạy thật nhanh, không được chờ ở bước ký.
        var scan = ScanAsync(staff, showId, gateId, token, "key-closing-race");

        // CHỖ PHÂN BIỆT: chờ đúng PHIÊN của lượt quét xếp hàng trên khoá cổng.
        //
        // Bản trước chỉ "delay rồi hỏi task còn chạy không" — trên máy chậm, lượt quét có
        // thể còn chưa chạy tới đâu, cũng ra "chưa xong", và test vẫn xanh dù không có khoá.
        // Nay ta nhận diện phiên theo CÂU LỆNH nó đang chờ (đọc SELECT ... gates ... FOR SHARE):
        // không có khoá thì câu lệnh đó không bao giờ xuất hiện trong hàng đợi ⇒ hết giờ ⇒ ĐỎ.
        await WaitUntilWaitingAsync(
            sql => sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)
                   && sql.Contains("\"Status\"", StringComparison.Ordinal)
                   && sql.Contains("gates", StringComparison.OrdinalIgnoreCase),
            "Lượt quét không xếp hàng trên khoá cổng — tức nó không khoá dòng cổng.");

        await held.CommitAsync();
        var result = await scan.WaitAsync(TimeSpan.FromSeconds(30));
        await closing.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Empty(await verify.CheckIns.ToListAsync());
        Assert.Equal(GateStatus.Inactive,
            await verify.Gates.AsNoTracking().Where(g => g.Id == gateId).Select(g => g.Status).SingleAsync());

        // Chờ tới khi CÓ MỘT phiên cụ thể đang chờ khoá mà câu lệnh của nó khớp, rồi mới coi
        // là đạt. Phiên của chính test (giữ khoá) không được tính: nó không chờ ai.
        async Task WaitUntilWaitingAsync(Func<string, bool> matchesSql, string message)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                var blocked = await QueryBlockedSessionsAsync();
                if (blocked.Any(matchesSql)) return;
                await Task.Delay(50);
            }

            throw new TimeoutException(message);
        }
    }

    /// <summary>
    /// Danh sách "pid câu lệnh" của các phiên ĐANG CHỜ KHOÁ trên chính database test.
    ///
    /// <para>Cần <c>wait_event_type = 'Lock'</c> chứ không phải "có khoá nào chưa được cấp":
    /// database test chạy song song nhiều suite, một khoá chờ của suite khác không được tính
    /// vào bằng chứng của test này. Cần cả <c>query</c> vì mới biết phiên đang chờ là ai —
    /// lệnh UPDATE của thao tác đóng cổng, hay SELECT của lượt quét.</para>
    /// </summary>
    private async Task<List<string>> QueryBlockedSessionsAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT pid::text || ' ' || coalesce(query, '')
            FROM pg_stat_activity
            WHERE wait_event_type = 'Lock'
              AND pid <> pg_backend_pid()
              AND datname = current_database()
            """, connection);

        await using var reader = await command.ExecuteReaderAsync();
        var blocked = new List<string>();
        while (await reader.ReadAsync()) blocked.Add(reader.GetString(0));
        return blocked;
    }

    [AdmissionPostgresFact]
    public async Task TwoTransactionsCanHoldTheSameGateLockAtOnce()
    {
        // Đây mới là test bảo vệ đúng yêu cầu "các lượt quét cùng cổng chạy SONG SONG".
        //
        // Test cao điểm 20 lượt ở dưới KHÔNG đủ: 20 lượt quét nối tiếp dưới khoá độc quyền vẫn
        // xanh, vì mỗi lượt chỉ mất vài mili giây. Chỉ có cách đo trực tiếp: hai transaction
        // phải cùng GIỮ được khoá cổng tại một thời điểm. Với FOR SHARE là được; với
        // FOR UPDATE thì lệnh thứ hai treo.
        //
        // Gọi GateRowLock.LockAsync — SQL thật của production, không viết lại trong test;
        // nếu đổi câu lệnh trong code thì test này đỏ.
        var (_, showId, gateId) = await SeedIssuedTicketAsync();
        await using (var seed = fixture.CreateAdmissionDb())
            await EnsureGateAsync(seed, showId, gateId);

        await using var first = new NpgsqlConnection(fixture.TestConnectionString);
        await first.OpenAsync();
        await using var firstTx = await first.BeginTransactionAsync();
        var a = await GateRowLock.LockAsync(first, (NpgsqlTransaction)firstTx, showId, gateId, CancellationToken.None);
        Assert.NotNull(a);

        await using var second = new NpgsqlConnection(fixture.TestConnectionString);
        await second.OpenAsync();
        await using var secondTx = await second.BeginTransactionAsync();

        // lock_timeout biến "treo vô hạn" thành lỗi rõ ràng, để khoá độc quyền làm test đỏ
        // ngay thay vì treo tới hết giờ rồi báo sai nguyên nhân.
        await using (var fast = new NpgsqlCommand("SET LOCAL lock_timeout = '3s'", second, secondTx))
            await fast.ExecuteNonQueryAsync();

        var b = await GateRowLock.LockAsync(second, (NpgsqlTransaction)secondTx, showId, gateId, CancellationToken.None);

        Assert.NotNull(b);
        Assert.Equal(gateId, b.Id);
        Assert.Equal(GateStatus.Active.ToString(), b.Status);
        await firstTx.RollbackAsync();
        await secondTx.RollbackAsync();
    }

    [AdmissionPostgresFact]
    public async Task GateRowLockRefusesToRunWithoutATransaction()
    {
        // Gọi với transaction null KHÔNG phải là "chạy không khoá cho an toàn": lệnh chạy ở
        // autocommit, PostgreSQL thả FOR SHARE ngay khi SELECT kết thúc, và hàm vẫn trả kết
        // quả đúng — tức khoá mất mà không có gì báo lỗi. Test này chốt lại việc API không
        // cho phép cách gọi đó, kể cả khi ai đó cố ép kiểu.
        var (_, showId, gateId) = await SeedIssuedTicketAsync();
        await using var seed = fixture.CreateAdmissionDb();
        await EnsureGateAsync(seed, showId, gateId);

        await using var connection = new NpgsqlConnection(fixture.TestConnectionString);
        await connection.OpenAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            GateRowLock.LockAsync(connection, null!, showId, gateId, CancellationToken.None));

        // Unit of work chưa BeginAsync cũng phải ném, chứ không khoá trên connection trần.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GateRowLock.LockAsync(fixture.CreateUow(), showId, gateId, CancellationToken.None));
    }

    [AdmissionPostgresFact]
    public async Task ManyScansOnTheSameGate_AllPassWithoutQueuingBehindEachOther()
    {
        // Cao điểm thật, nhưng KHÔNG phải phép thử quyết định về khoá.
    //
    // Nó bảo vệ điều khác: 20 lượt quét thật đi qua 20 transaction thật (kiểm tra rò connection,
    // deadlock, giới hạn pool) và không lượt nào rơi. Nó KHÔNG phân biệt khoá chia sẻ với khoá
    // độc quyền — 20 lượt nối tiếp dưới FOR UPDATE vẫn xanh, vì mỗi lượt chỉ vài mili giây.
    // Phép thử đó là TwoTransactionsCanHoldTheSameGateLockAtOnce.
    //
    // Nhiều VÉ khác nhau: cùng một vé chỉ quét được một lần, nếu dùng chung vé thì chỉ 1 lượt
    // được nhận và test thành vô nghĩa.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var tickets = new List<Guid> { ticket };
        for (var i = 1; i < 20; i++)
            tickets.Add(await IssueExtraTicketAsync(showId));

        await using (var probe = fixture.CreateTicketingDb())
            Assert.Equal(20, await probe.Tickets.CountAsync(x => x.ShowId == showId));

        // Ký TRƯỚC, tuần tự: phép thử này về khoá cổng, không về đường ký token. Gọi SignToken
        // bên trong Task.Run tranh chấp trạng thái signer và cho lỗi token ngẫu nhiên, biến
        // một test về khoá thành test về crypto.
        var signed = tickets
            .Select((t, i) => (Token: SignToken(t, showId, 1), Key: $"key-shared-{i}"))
            .ToArray();

        var outcomes = await Task.WhenAll(
                signed.Select(x => Task.Run(() => ScanAsync(staff, showId, gateId, x.Token, x.Key))))
            .WaitAsync(TimeSpan.FromSeconds(60));

        var distribution = string.Join(
            " | ", outcomes.GroupBy(r => $"{r.Code}/{r.Status}/{r.Body}")
                .Select(g => $"{g.Key} x{g.Count()}"));
        Assert.True(
            outcomes.Count(r => r.Code == CheckInResultCode.Accepted) == 20,
            $"Cả 20 lượt quét phải được nhận nếu khoá là chia sẻ. Thực tế: {distribution}");
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(20, await verify.CheckIns.CountAsync());
    }

    /// <summary>Phát thêm một vé đã phát hành cho show có sẵn — để cao điểm có nhiều vé khác nhau.</summary>
    private async Task<Guid> IssueExtraTicketAsync(Guid showId)
    {
        var ticketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        await using (var booking = fixture.CreateBookingDb())
        {
            var holdId = Guid.NewGuid();
            booking.Holds.Add(new global::Ticketing.Booking.Domain.Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.HoldStatus.Active,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new global::Ticketing.Booking.Domain.Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.OrderStatus.Paid,
                AmountMinor = 12500, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                PaidAt = DateTime.UtcNow.AddMinutes(-1)
            }));
            booking.OrderItems.Add(new global::Ticketing.Booking.Domain.OrderItem
            {
                Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(),
                UnitPriceMinor = 12500, Quantity = 1
            });
            await booking.SaveChangesAsync();
        }

        await using var ticketing = fixture.CreateTicketingDb();
        ticketing.Tickets.Add(new global::Ticketing.Ticketing.Domain.Ticket
        {
            Id = ticketId, OrderItemId = itemId, Ordinal = 1, ShowId = showId,
            ActorId = actorId, Status = global::Ticketing.Ticketing.Domain.TicketStatus.Issued,
            TokenVersion = 1, CreatedAt = DateTime.UtcNow
        });
        await ticketing.SaveChangesAsync();
        return ticketId;
    }

    [AdmissionPostgresFact]
    public async Task ScanAtAGateOfAnotherShow_Is403_AndTheTicketIsNotWritten()
    {
        // Cổng thật, nhưng thuộc show khác. Trước khi có bảng gates thì request này chỉ bị
        // chặn vô tình bởi việc thiếu assignment — còn bây giờ nó bị chặn vì chính cổng.
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var otherShowId = Guid.NewGuid();

        await using (var db = fixture.CreateAdmissionDb())
        {
            var foreignGate = await AdmissionPostgresFixture.SeedGateAsync(db, otherShowId, "A");
            // Cấp phân công cho CẶP (otherShow, foreignGate) — cặp này hợp lệ về mặt dữ liệu.
            await new CheckInAssignmentStore(db).GrantAsync(
                new AssignmentGrantRequest(staff, otherShowId, foreignGate.Id, Guid.NewGuid(), Guid.NewGuid(),
                    AdmissionPermissions.CheckInExecute, DateTime.UtcNow.AddMinutes(-1), null),
                DateTime.UtcNow, CancellationToken.None);
            LastForeignGateId = foreignGate.Id;
        }

        // Nhưng request lại khai showId = show của vé → gate không thuộc show trong request.
        var result = await ScanAsync(staff, showId, LastForeignGateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Empty(await verify.CheckIns.ToListAsync());
    }

    private Guid LastForeignGateId { get; set; }

    [AdmissionPostgresFact]
    public async Task StaffAssignedToAnotherShowOrGate_Is403()    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        // Cổng thứ hai CỦNG show: hợp lệ nhưng staff chưa được phân công ở đó — đúng nhánh
        // assignment muốn kiểm.
        var otherGateOfSameShow = Guid.NewGuid();
        await using (var seed = fixture.CreateAdmissionDb())
            await EnsureGateAsync(seed, showId, otherGateOfSameShow);

        var wrongGate = await ScanAsync(staff, showId, otherGateOfSameShow, SignToken(ticket, showId, 1), NewKey());
        // Show khác: gate thuộc show gốc nên bị chặn ngay ở bước kiểm cổng — cũng 403, và
        // đây chính là hành vi mới: cổng phải thuộc đúng show trong request.
        var wrongShow = await ScanAsync(staff, Guid.NewGuid(), gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, wrongGate.Code);
        Assert.Equal(CheckInResultCode.Forbidden, wrongShow.Code);
    }

    [AdmissionPostgresFact]
    public async Task RevokedAssignment_TakesEffectOnTheVeryNextRequest()
    {
        // D8: thu hồi phải có hiệu lực ngay, không đợi token/claim hết hạn.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var assignmentId = await GrantAssignmentAsync(staff, showId, gateId);

        await using (var db = fixture.CreateAdmissionDb())
        {
            var ok = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());
            Assert.Equal(CheckInResultCode.Accepted, ok.Code);
        }

        await using (var revokeContext = fixture.CreateAdmissionDb())
            await new CheckInAssignmentStore(revokeContext)
                .RevokeAsync(assignmentId, LastGrantedOrganization, DateTime.UtcNow, CancellationToken.None);

        // Vé khác, cùng show/cổng: sau khi thu hồi assignment thì phải bị chặn ngay.
        var (secondTicketId, _, _) = await SeedIssuedTicketAsync();
        var denied = await ScanAsync(staff, showId, gateId, SignToken(secondTicketId, showId, 1), NewKey());
        Assert.Equal(CheckInResultCode.Forbidden, denied.Code);
    }

    [AdmissionPostgresFact]
    public async Task CrossOrganizationAssignment_DoesNotOpenAnotherGatesShow()
    {
        // Assignment mang organizationId của tổ chức A; staff ở tổ chức B không được nhờ đó mở
        // quyền ở show của tổ chức A. Ở Phase 9, ranh giới tổ chức do permission org-scoped của
        // Identity giữ; bản ghi assignment chỉ cấp quyền trong đúng show/cổng đã gán.
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var otherOrganization = Guid.NewGuid();
        await using (var db = fixture.CreateAdmissionDb())
        {
            await EnsureGateAsync(db, showId, gateId);
            await new CheckInAssignmentStore(db).GrantAsync(
                new AssignmentGrantRequest(staff, showId, gateId, otherOrganization, otherOrganization,
                    AdmissionPermissions.CheckInExecute, DateTime.UtcNow.AddMinutes(-1), null),
                DateTime.UtcNow, CancellationToken.None);
        }

        var denied = await ScanAsync(staff, Guid.NewGuid(), gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, denied.Code);
    }

    // ------------------------------------------------------------------
    // Concurrency
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task OneHundredConcurrentScans_AcceptExactlyOnce()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);

        // 100 scanner thật, mỗi cái một Idempotency-Key khác nhau (giống 100 máy quét cùng vé).
        var results = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(i => Task.Run(() => ScanAsync(staff, showId, gateId, token, $"key-{i}"))));

        Assert.Equal(1, results.Count(r => r.Code == CheckInResultCode.Accepted));
        Assert.Equal(99, results.Count(r => r.Code == CheckInResultCode.AlreadyUsed));

        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(1, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task OneHundredConcurrentScans_WithTheSameKey_StillAcceptExactlyOnce()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticket, showId, 1);
        const string key = "shared-key";

        var results = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(_ => Task.Run(() => ScanAsync(staff, showId, gateId, token, key))));

        // Mọi request cùng key đều phải nhận CÙNG một kết quả (Accepted hoặc replay của nó).
        Assert.DoesNotContain(results, r => r.Code == CheckInResultCode.AlreadyUsed);
        Assert.DoesNotContain(results, r => r.Code == CheckInResultCode.IdempotencyKeyReused);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(1, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task RevokeRacingWithScan_NeverProducesAnAcceptedScanOfAStaleTicket()
    {
        // Chạy thật: quét vé và hoàn tiền (lệnh TicketRevoker thật) cùng lúc, lặp lại nhiều vòng.
        // Bất biến bắt buộc: hoặc vé bị thu hồi trước (scan bị từ chối), hoặc scan được nhận
        // và vé vẫn bị thu hồi sau đó — tuyệt đối không có vé "Issued + tokenVersion cũ" bị nhận.
        for (var round = 0; round < 5; round++)
        {
            await fixture.ResetAsync();
            var (ticketId, showId, orderId) = await SeedIssuedTicketAsync();
            var staff = Guid.NewGuid();
            var gateId = Guid.NewGuid();
            await GrantAssignmentAsync(staff, showId, gateId);
            var token = SignToken(ticketId, showId, 1);

            var scanTask = Task.Run(() => ScanAsync(staff, showId, gateId, token, NewKey()));
            var revokeTask = Task.Run(() => RevokeAsync(orderId));
            await Task.WhenAll(scanTask, revokeTask);

            var state = await ReadTicketAsync(ticketId);
            Assert.Equal(TicketState.Revoked, state.State);
            Assert.True(
                scanTask.Result.Code is CheckInResultCode.Accepted or CheckInResultCode.Revoked,
                $"scan returned {scanTask.Result.Code}");

            // Nếu scan được nhận, dòng check-in phải tồn tại và mang snapshot đúng vé.
            await using var db = fixture.CreateAdmissionDb();
            var rows = await db.CheckIns.AsNoTracking().Where(c => c.TicketId == ticketId).ToListAsync();
            Assert.True(rows.Count <= 1);
        }
    }

    // ------------------------------------------------------------------
    // D15 (chốt 2026-10-02) — hoàn tiền thu hồi vé ĐÃ có check-in
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task RefundRevokesATicketThatWasAlreadyAdmitted_AndFlagsItForManualReview()
    {
        await fixture.ResetAsync();
        var (ticketId, showId, orderId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        // Vé hợp lệ đã vào cổng.
        var accepted = await ScanAsync(staff, showId, gateId, SignToken(ticketId, showId, 1), NewKey());
        Assert.Equal(CheckInResultCode.Accepted, accepted.Code);

        var audit = new CapturingAuditWriter();
        var revoked = await RevokeAsync(orderId, audit);

        // Chính sách D15: vé vẫn bị thu hồi (token chết cho mọi lần dùng sau)…
        Assert.Equal(1, revoked.Revoked);
        Assert.Equal(1, revoked.RevokedAfterCheckIn);

        var state = await ReadTicketAsync(ticketId);
        Assert.Equal(TicketState.Revoked, state.State);
        Assert.True(state.TokenVersion > 1, "thu hồi phải tăng TokenVersion để token cũ hỏng");

        // …nhưng lịch sử Accepted của Admission được giữ nguyên.
        await using var db = fixture.CreateAdmissionDb();
        var checkIns = await db.CheckIns.AsNoTracking().Where(c => c.TicketId == ticketId).ToListAsync();
        Assert.Single(checkIns);

        // …và có một tín hiệu manual-review để vận hành đi rà.
        var entry = Assert.Single(audit.Entries);
        Assert.Equal(TicketRevoker.RevokedAfterCheckInAction, entry.Action);
        Assert.Equal("ticket", entry.TargetType);
        Assert.Equal(ticketId.ToString(), entry.TargetId);
        Assert.Equal("true", entry.Metadata!.Values["needsManualReview"]);
        Assert.Equal(orderId.ToString(), entry.Metadata.Values["orderId"]);
        // tokenVersion trong audit phải là số MỚI của vé, đúng bằng số trên vé — không phải
        // số cũ cộng thêm, và không phải chuỗi nối ("2" thành "21"). Vận hành đối chiếu vé
        // chết với log thu hồi bằng chính số này.
        Assert.Equal(state.TokenVersion.ToString(), entry.Metadata.Values["tokenVersion"]);
        // Actor rỗng: sự kiện do payment.refunded kích hoạt, không phải một người dùng.
        Assert.Null(entry.ActorUserId);
    }

    [AdmissionPostgresFact]
    public async Task RefundOfANeverUsedTicket_WritesNoManualReviewAudit()
    {
        await fixture.ResetAsync();
        var (_, _, orderId) = await SeedIssuedTicketAsync();

        var audit = new CapturingAuditWriter();
        var revoked = await RevokeAsync(orderId, audit);

        Assert.Equal(1, revoked.Revoked);
        Assert.Equal(0, revoked.RevokedAfterCheckIn);
        Assert.Empty(audit.Entries);
    }

    // ------------------------------------------------------------------
    // D6 (chốt 2026-10-02) — fail-closed khi không lấy được khóa xác minh
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task BrokenKeyRing_FailsClosedWithA503_AndLeavesTheScanRetryable()
    {
        await fixture.ResetAsync();
        var (ticketId, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var token = SignToken(ticketId, showId, 1);
        var key = NewKey();

        await using var db = fixture.CreateAdmissionDb();

        var broken = NewService(db, staff, NullLogger<CheckInService>.Instance,
            new ThrowingQrKeyProvider());
        // Provider hỏng ⇒ không xác minh được ⇒ KHÔNG cho vào cổng.
        var failed = await broken.ExecuteAsync(
            new CheckInRequest(showId, token, gateId), key, staff, "corr-1", CancellationToken.None);

        Assert.Equal(CheckInResultCode.QrKeysUnavailable, failed.Code);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, failed.Status);
        var body = JsonSerializer.Serialize(failed.Body);
        Assert.Contains("QR_KEYS_UNAVAILABLE", body, StringComparison.Ordinal);

        // Quan trọng: bản ghi idempotency phải được rollback, không phải ghi kết quả "từ chối".
        // Nếu ghi, cùng Idempotency-Key sẽ đổi thành từ chối vĩnh viễn sau khi cấu hình được sửa.
        await using var check = fixture.CreateAdmissionDb();
        Assert.Empty(await check.IdempotencyRecords.AsNoTracking().ToListAsync());
        Assert.Empty(await check.CheckIns.AsNoTracking().ToListAsync());

        // Cấu hình sửa xong ⇒ thử lại CÙNG key phải chạy bình thường (không bị kẹt vĩnh viễn).
        var recovered = await ScanAsync(staff, showId, gateId, token, key);
        Assert.Equal(CheckInResultCode.Accepted, recovered.Code);
    }

    // ------------------------------------------------------------------
    // Không rò token
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task Logs_NeverContainTheRawToken()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var token = SignToken(ticket, showId, 1);

        var capture = new CapturingLogger<CheckInService>();
        await using (var db = fixture.CreateAdmissionDb())
        {
            // Nhánh từ chối (chưa có assignment) — đúng nhánh có ghi log audit.
            var denied = NewService(db, staff, capture).ExecuteAsync(
                new CheckInRequest(showId, token, gateId), NewKey(), staff, "corr-1", CancellationToken.None);
            Assert.Equal(CheckInResultCode.Forbidden, (await denied).Code);
        }

        // Nhánh chấp nhận cũng phải log mà không lộ token.
        await GrantAssignmentAsync(staff, showId, gateId);
        await using (var db = fixture.CreateAdmissionDb())
        {
            var accepted = NewService(db, staff, capture).ExecuteAsync(
                new CheckInRequest(showId, token, gateId), NewKey(), staff, "corr-2", CancellationToken.None);
            Assert.Equal(CheckInResultCode.Accepted, (await accepted).Code);
        }

        var log = string.Join("\n", capture.Messages);
        Assert.NotEmpty(capture.Messages);
        Assert.DoesNotContain(token, log, StringComparison.Ordinal);
        // Chữ ký cũng không được lọt qua log.
        Assert.DoesNotContain(token.Split('.')[2], log, StringComparison.Ordinal);
        // Payload vé (chứa ticketId/showId) cũng không nên xuất hiện dưới dạng token gốc.
        Assert.Contains("check-in", log, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------
    // Check-in thủ công của Ban tổ chức
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_RecordsManualMethodAndOperator_WithoutGate()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync(seatLabel: "D-4");
        var organizer = Guid.NewGuid();

        var result = await ManualCheckInAsync(showId, ticket, organizer);

        Assert.Equal(CheckInResultCode.Accepted, result.Code);
        Assert.Equal(200, result.Status);
        var response = Assert.IsType<ManualCheckInResponse>(result.Body);
        Assert.Equal("Manual", response.Method);
        Assert.Equal("D-4", response.SeatLabel);

        await using var db = fixture.CreateAdmissionDb();
        var stored = await db.CheckIns.AsNoTracking().SingleAsync();
        Assert.Equal(CheckInMethod.Manual, stored.Method);
        Assert.Null(stored.GateId);
        Assert.Equal(organizer, stored.StaffUserId);
        Assert.Equal("D-4", stored.SeatLabel);
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_ThenQrScan_IsAlreadyUsed()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var manual = await ManualCheckInAsync(showId, ticket, Guid.NewGuid());
        var scan = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Accepted, manual.Code);
        Assert.Equal(CheckInResultCode.AlreadyUsed, scan.Code);
        Assert.Equal(409, scan.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(1, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_ThenOfflineSync_LosesToTheManualCheckIn()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        var bundle = await CreateOfflineBundleAsync(staff, showId, gateId);

        await ManualCheckInAsync(showId, ticket, Guid.NewGuid());
        var offline = await ProcessOfflineAsync(staff, bundle.BundleId,
            new OfflineQueuedScan(Guid.NewGuid(), SignToken(ticket, showId, 1),
                new DateTimeOffset(bundle.IssuedAt.AddMinutes(1), TimeSpan.Zero)), "device-late");

        Assert.NotEqual("Accepted", offline.Outcome);
        await using var db = fixture.CreateAdmissionDb();
        var stored = await db.CheckIns.AsNoTracking().SingleAsync();
        Assert.Equal(CheckInMethod.Manual, stored.Method);
        Assert.Null(stored.SourceEventId);
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_AfterQrScan_IsAlreadyUsedWithTheFirstTime()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);
        await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        var manual = await ManualCheckInAsync(showId, ticket, Guid.NewGuid());

        Assert.Equal(CheckInResultCode.AlreadyUsed, manual.Code);
        Assert.Equal(409, manual.Status);
        var json = JsonSerializer.Serialize(manual.Body);
        Assert.Contains("TICKET_ALREADY_USED", json, StringComparison.Ordinal);
        Assert.Contains("firstCheckedInAt", json, StringComparison.Ordinal);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(CheckInMethod.Qr, (await db.CheckIns.AsNoTracking().SingleAsync()).Method);
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_Twice_KeepsOneRow()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();

        var first = await ManualCheckInAsync(showId, ticket, Guid.NewGuid());
        var second = await ManualCheckInAsync(showId, ticket, Guid.NewGuid());

        Assert.Equal(CheckInResultCode.Accepted, first.Code);
        Assert.Equal(CheckInResultCode.AlreadyUsed, second.Code);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(1, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_RevokedTicket_IsRejected()
    {
        var (ticket, showId, orderId) = await SeedIssuedTicketAsync();
        await RevokeAsync(orderId);

        var result = await ManualCheckInAsync(showId, ticket, Guid.NewGuid());

        Assert.Equal(CheckInResultCode.Revoked, result.Code);
        Assert.Equal(409, result.Status);
        Assert.Contains("TICKET_REVOKED", JsonSerializer.Serialize(result.Body), StringComparison.Ordinal);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(0, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_TicketOfAnotherShow_IsNotFound()
    {
        var (ticket, _, _) = await SeedIssuedTicketAsync();

        var result = await ManualCheckInAsync(Guid.NewGuid(), ticket, Guid.NewGuid());

        Assert.Equal(CheckInResultCode.TicketNotFound, result.Code);
        Assert.Equal(404, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(0, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task ManualCheckIn_CancelledShow_IsRejected()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();

        var result = await ManualCheckInAsync(showId, ticket, Guid.NewGuid(), showCancelled: true);

        Assert.Equal(CheckInResultCode.ShowCancelled, result.Code);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Equal(0, await db.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task Database_RejectsQrCheckInWithoutGate()
    {
        var (ticket, showId, _) = await SeedIssuedTicketAsync();
        await using var db = fixture.CreateAdmissionDb();
        db.CheckIns.Add(new CheckIn
        {
            Id = Guid.NewGuid(), TicketId = ticket, ShowId = showId, GateId = null,
            Method = CheckInMethod.Qr, StaffUserId = Guid.NewGuid(), CheckedInAt = DateTime.UtcNow
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private TestKeyRing Keys => _keys ??= new TestKeyRing();

    private async Task<OfflineCheckInBundleResponse> CreateOfflineBundleAsync(
        Guid staffUserId, Guid showId, Guid gateId)
    {
        await using var admission = fixture.CreateAdmissionDb();
        await using var ticketing = fixture.CreateTicketingDb();
        var service = new OfflineCheckInBundleService(
            admission, TestStaffEligibility.AllowAll(), new GateStore(admission), new TicketStateReader(ticketing),
            new TicketQrKeyProvider(Keys.Ring),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience }), TimeProvider.System);
        return await service.CreateAsync(staffUserId, showId, gateId, CancellationToken.None)
               ?? throw new InvalidOperationException("Offline bundle was not created for an active assignment.");
    }

    private async Task<OfflineSyncScanResult> ProcessOfflineAsync(
        Guid staffUserId, Guid bundleId, OfflineQueuedScan scan, string deviceId)
    {
        await using var admission = fixture.CreateAdmissionDb();
        using var metrics = new CheckInMetrics();
        var processor = new OfflineCheckInEventProcessor(
            admission, TestStaffEligibility.AllowAll(), fixture.CreateUow(), new TicketStateGuard(), new TicketQrKeyProvider(Keys.Ring),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0 }),
            metrics, NullLogger<OfflineCheckInEventProcessor>.Instance);
        return await processor.ProcessAsync(staffUserId, bundleId, scan, deviceId, CancellationToken.None);
    }

    private ServiceProvider BuildOfflineProcessorProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => fixture.CreateAdmissionDb());
        services.AddScoped<ICrossModuleUnitOfWork>(_ => fixture.CreateUow());
        services.AddSingleton<ITicketStateGuard, TicketStateGuard>();
        services.AddSingleton<ITicketQrKeyProvider>(new TicketQrKeyProvider(Keys.Ring));
        services.AddSingleton(Options.Create(new AdmissionQrOptions
        {
            Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0
        }));
        services.AddSingleton<CheckInMetrics>();
        services.AddSingleton(TestStaffEligibility.AllowAll());
        services.AddScoped<OfflineCheckInEventProcessor>();
        return services.BuildServiceProvider();
    }

    private string SignToken(Guid ticketId, Guid showId, int tokenVersion) =>
        Keys.Signer.Sign(ticketId, showId, tokenVersion, DateTimeOffset.UtcNow.AddHours(2)).Token;

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private CheckInService NewService(
        AdmissionDbContext db, Guid staffUserId, ILogger<CheckInService> logger,
        ITicketQrKeyProvider? keys = null, ICatalogShowScheduleReader? schedule = null)
    {
        var uow = fixture.CreateUow();
        return new CheckInService(
            db,
            uow,
            new TicketStateGuard(),
            keys ?? new TicketQrKeyProvider(Keys.Ring),
            schedule ?? new StubShowScheduleReader(false),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0 }),
            new CheckInAuthorizationService(
                new CheckInAssignmentStore(db), new StubCurrentUser(staffUserId), TestStaffEligibility.AllowAll()),
                        new CheckInIdempotencyStore(uow),
            TimeProvider.System,
            logger);
    }

    /// <summary>
    /// D6: provider không cấp được key (key ring hỏng cấu hình). Đúng loại lỗi mà key ring thật
    /// ném — nếu service chỉ bắt một loại lỗi riêng của module Ticketing thì nó không bắt được
    /// lỗi này, đó chính là lý do phải bắt ở tầng contract.
    /// </summary>
    private sealed class ThrowingQrKeyProvider : ITicketQrKeyProvider
    {
        public Task<IReadOnlyList<TicketQrPublicKey>> GetVerificationKeysAsync(
            CancellationToken cancellationToken = default) =>
            throw new TicketQrKeyUnavailableException("QR signing key is not configured.");
    }

    private sealed class StubShowScheduleReader(bool isCancelled) : ICatalogShowScheduleReader
    {
        public Task<ShowScheduleDto?> GetScheduleAsync(Guid showId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ShowScheduleDto?>(new ShowScheduleDto(
                DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(2), isCancelled));
    }

    private async Task<CheckInOutcomeResult> ManualCheckInAsync(
        Guid showId, Guid ticketId, Guid operatorUserId, bool showCancelled = false)
    {
        await using var db = fixture.CreateAdmissionDb();
        var service = new ManualCheckInService(
            db, fixture.CreateUow(), new TicketStateGuard(), new StubShowScheduleReader(showCancelled),
            NullLogger<ManualCheckInService>.Instance);
        return await service.ExecuteAsync(showId, ticketId, operatorUserId, "corr-manual", CancellationToken.None);
    }

    private async Task<CheckInOutcomeResult> ScanAsync(
        Guid staffUserId, Guid showId, Guid gateId, string token, string? key, bool showCancelled = false)
    {
        await using var db = fixture.CreateAdmissionDb();
        // Mỗi lần gọi cần uow RIÊNG: CheckInService dispose uow sau khi xong.
        var uow = fixture.CreateUow();
        var service = new CheckInService(
            db, uow, new TicketStateGuard(), new TicketQrKeyProvider(Keys.Ring),
            new StubShowScheduleReader(showCancelled),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0 }),
            new CheckInAuthorizationService(
                new CheckInAssignmentStore(db), new StubCurrentUser(staffUserId), TestStaffEligibility.AllowAll()),
                        new CheckInIdempotencyStore(uow),
            TimeProvider.System,
            NullLogger<CheckInService>.Instance);

        return await service.ExecuteAsync(
            new CheckInRequest(showId, token, gateId), key, staffUserId, "corr-test", CancellationToken.None);
    }

    private async Task<Guid> GrantAssignmentAsync(Guid staffUserId, Guid showId, Guid gateId)
    {
        await using var db = fixture.CreateAdmissionDb();
        // Cổng phải có thật: cấp phân công cho một cổng không tồn tại là thứ mà FK composite
        // chặn, nên test hợp lệ phải seed cổng trước.
        await EnsureGateAsync(db, showId, gateId);
        var organization = Guid.NewGuid();
        var assignment = await new CheckInAssignmentStore(db).GrantAsync(
            new AssignmentGrantRequest(
                staffUserId, showId, gateId, organization, Guid.NewGuid(),
                AdmissionPermissions.CheckInExecute, DateTime.UtcNow.AddMinutes(-1), null),
            DateTime.UtcNow, CancellationToken.None);
        LastGrantedOrganization = organization;
        return assignment.Id;
    }

    /// <summary>
    /// Bảo đảm có dòng <c>gates</c> với đúng id được yêu cầu (nếu chưa có) để các kịch bản
    /// cũ — vốn chọn gateId ngẫu nhiên rồi cấp phân công — vẫn chạy được mà không phải sửa
    /// từng call site.
    /// </summary>
    private static async Task<Gate> EnsureGateAsync(
        AdmissionDbContext db, Guid showId, Guid gateId, GateStatus status = GateStatus.Active)
    {
        var existing = await db.Gates.SingleOrDefaultAsync(g => g.Id == gateId, CancellationToken.None);
        if (existing is not null) return existing;

        db.Gates.Add(new Gate
        {
            Id = gateId,
            ShowId = showId,
            Code = $"G{gateId.ToString("N")[..8]}",
            Name = "Cổng kiểm thử",
            Status = status,
            CreatedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(CancellationToken.None);
        return await db.Gates.AsNoTracking().SingleAsync(g => g.Id == gateId, CancellationToken.None);
    }

    /// <summary>Tổ chức của lần cấp gần nhất, để test thu hồi đúng phạm vi.</summary>
    private Guid LastGrantedOrganization { get; set; }

    private async Task<TicketRevocationResult> RevokeAsync(Guid orderId, IAuditLogWriter? audit = null)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        try
        {
            // D15: revoker hỏi Admission "vé nào đã vào cổng" qua contract. Test này có
            // AdmissionDbContext thật nên dùng lookup thật chứ không stub rỗng.
            await using var admission = fixture.CreateAdmissionDb();
            return await new TicketRevoker(
                    ticketing, new OrderTicketingReader(booking, uow), uow,
                    new AdmissionAcceptedTicketLookup(admission),
                    audit ?? new CapturingAuditWriter(),
                    new InMemoryInboxRepository(),
                    NullLogger<TicketRevoker>.Instance)
                .RevokeOrderAsync(orderId, TicketRevoker.PaymentRefundedReason, CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    /// <summary>Ghi audit vào bộ nhớ để assert; không đụng PostgreSQL.</summary>
    private sealed class CapturingAuditWriter : IAuditLogWriter
    {
        public List<AuditLogEntry> Entries { get; } = new();

        public Task WriteAsync(AuditLogEntry entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task WriteInTransactionAsync(
            AuditLogEntry entry, NpgsqlConnection connection, NpgsqlTransaction transaction,
            CancellationToken ct = default) => WriteAsync(entry, ct);
    }

    private async Task<(Guid ticket, Guid showId, Guid orderId)> SeedIssuedTicketAsync(
        string? seatLabel = null)
    {
        var actorId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        await using (var booking = fixture.CreateBookingDb())
        {
            var holdId = Guid.NewGuid();
            booking.Holds.Add(new global::Ticketing.Booking.Domain.Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.HoldStatus.Active,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new global::Ticketing.Booking.Domain.Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.OrderStatus.Paid,
                AmountMinor = 12500, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                PaidAt = DateTime.UtcNow.AddMinutes(-1)
            }));
            booking.OrderItems.Add(new global::Ticketing.Booking.Domain.OrderItem
            {
                Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(),
                UnitPriceMinor = 12500, Quantity = 1
            });
            await booking.SaveChangesAsync();
        }

        await using (var ticketing = fixture.CreateTicketingDb())
        {
            ticketing.Tickets.Add(new global::Ticketing.Ticketing.Domain.Ticket
            {
                Id = ticketId, OrderItemId = itemId, Ordinal = 1, ShowId = showId,
                ActorId = actorId, Status = global::Ticketing.Ticketing.Domain.TicketStatus.Issued,
                TokenVersion = 1, SeatLabel = seatLabel,
                SectionId = seatLabel is null ? null : Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow
            });
            await ticketing.SaveChangesAsync();
        }

        return (ticketId, showId, orderId);
    }

    private async Task<TicketStateSnapshot> ReadTicketAsync(Guid ticketId)
    {
        await using var db = fixture.CreateTicketingDb();
        return await new TicketStateReader(db).GetSnapshotAsync(ticketId)
               ?? throw new InvalidOperationException("ticket vanished");
    }

    private async Task SetTicketStateAsync(Guid ticketId, TicketState state, int tokenVersion)
    {
        await using var db = fixture.CreateTicketingDb();
        var ticket = await db.Tickets.SingleAsync(t => t.Id == ticketId);
        ticket.Status = state == TicketState.Revoked
            ? global::Ticketing.Ticketing.Domain.TicketStatus.Revoked
            : global::Ticketing.Ticketing.Domain.TicketStatus.Issued;
        ticket.TokenVersion = tokenVersion;
        if (state == TicketState.Revoked) ticket.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - padded.Length % 4) % 4), '='));
    }

    private sealed class StubCurrentUser(Guid? userId) : ICurrentUserContext
    {
        public Guid? UserId { get; } = userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => UserId is not null;
        public IReadOnlyList<string> Roles => [];
        public IReadOnlyList<string> Permissions => [AdmissionPermissions.CheckInExecute];
        public bool HasPermission(string permission) =>
            Permissions.Contains(permission, StringComparer.OrdinalIgnoreCase);
        public bool HasRole(string role) => false;
    }

    /// <summary>Key ring thật (P-256) sinh trong test, giống secret manager sẽ cấp.</summary>
    private sealed class TestKeyRing
    {
        public TestKeyRing()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var options = Options.Create(new QrSigningOptions
            {
                Issuer = Issuer,
                Audience = Audience,
                ExpiryBuffer = TimeSpan.FromHours(24),
                Keys =
                [
                    new QrKeyOptions
                    {
                        Kid = "test-key",
                        PrivateKeyPem = ecdsa.ExportPkcs8PrivateKeyPem(),
                        NotBefore = DateTimeOffset.UnixEpoch,
                        Status = QrKeyStatus.Active
                    }
                ]
            });
            Ring = new QrKeyRing(options);
            Signer = new TicketQrSigner(Ring, options);
        }

        public QrKeyRing Ring { get; }
        public ITicketQrSigner Signer { get; }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
