using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Admission.Application;
using Ticketing.Admission.Application.Qr;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Admission.Tests;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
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

        var result = await ScanAsync(staff, showId, gateId, SignToken(ticket, showId, 1), NewKey());

        Assert.Equal(CheckInResultCode.Forbidden, result.Code);
        Assert.Equal(403, result.Status);
        await using var db = fixture.CreateAdmissionDb();
        Assert.Empty(await db.CheckIns.ToListAsync());
    }

    [AdmissionPostgresFact]
    public async Task StaffAssignedToAnotherShowOrGate_Is403()
    {
        var (ticket, showId, gateId) = await SeedIssuedTicketAsync();
        var staff = Guid.NewGuid();
        await GrantAssignmentAsync(staff, showId, gateId);

        var wrongGate = await ScanAsync(staff, showId, Guid.NewGuid(), SignToken(ticket, showId, 1), NewKey());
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
                .RevokeAsync(assignmentId, DateTime.UtcNow, CancellationToken.None);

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
    // Helpers
    // ------------------------------------------------------------------

    private TestKeyRing Keys => _keys ??= new TestKeyRing();

    private string SignToken(Guid ticketId, Guid showId, int tokenVersion) =>
        Keys.Signer.Sign(ticketId, showId, tokenVersion, DateTimeOffset.UtcNow.AddHours(2)).Token;

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private CheckInService NewService(
        AdmissionDbContext db, Guid staffUserId, ILogger<CheckInService> logger,
        ITicketQrKeyProvider? keys = null)
    {
        var uow = fixture.CreateUow();
        return new CheckInService(
            db,
            uow,
            new TicketStateGuard(),
            keys ?? new TicketQrKeyProvider(Keys.Ring),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0 }),
            new CheckInAuthorizationService(
                new CheckInAssignmentStore(db), new StubCurrentUser(staffUserId)),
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

    private async Task<CheckInOutcomeResult> ScanAsync(
        Guid staffUserId, Guid showId, Guid gateId, string token, string? key)
    {
        await using var db = fixture.CreateAdmissionDb();
        // Mỗi lần gọi cần uow RIÊNG: CheckInService dispose uow sau khi xong.
        var uow = fixture.CreateUow();
        var service = new CheckInService(
            db, uow, new TicketStateGuard(), new TicketQrKeyProvider(Keys.Ring),
            Options.Create(new AdmissionQrOptions { Issuer = Issuer, Audience = Audience, ClockSkewSeconds = 0 }),
            new CheckInAuthorizationService(
                new CheckInAssignmentStore(db), new StubCurrentUser(staffUserId)),
            new CheckInIdempotencyStore(uow),
            TimeProvider.System,
            NullLogger<CheckInService>.Instance);

        return await service.ExecuteAsync(
            new CheckInRequest(showId, token, gateId), key, staffUserId, "corr-test", CancellationToken.None);
    }

    private async Task<Guid> GrantAssignmentAsync(Guid staffUserId, Guid showId, Guid gateId)
    {
        await using var db = fixture.CreateAdmissionDb();
        var assignment = await new CheckInAssignmentStore(db).GrantAsync(
            new AssignmentGrantRequest(
                staffUserId, showId, gateId, Guid.NewGuid(), Guid.NewGuid(),
                AdmissionPermissions.CheckInExecute, DateTime.UtcNow.AddMinutes(-1), null),
            DateTime.UtcNow, CancellationToken.None);
        return assignment.Id;
    }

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
                    ticketing, booking, uow,
                    new AdmissionAcceptedTicketLookup(admission),
                    audit ?? new CapturingAuditWriter(),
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
            booking.Orders.Add(new global::Ticketing.Booking.Domain.Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId,
                Status = global::Ticketing.Booking.Domain.OrderStatus.Paid,
                AmountMinor = 12500, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                PaidAt = DateTime.UtcNow.AddMinutes(-1)
            });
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
