using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Prompt 7 — persistence của check-in trên PostgreSQL thật.
///
/// <para>Đây là nơi ràng buộc DB được chứng minh, không phải check ở tầng application: FK sang
/// <c>tickets</c>, unique một-accepted-mỗi-vé, unique scope idempotency, và tính nguyên tử của
/// cặp "bản ghi idempotency + dòng check-in".</para>
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class AdmissionPersistenceTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ------------------------------------------------------------------
    // Migration và FK
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task Migration_CreatesTheAdmissionTablesIncludingGates()
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT table_name FROM information_schema.tables
            WHERE table_schema = 'public'
              AND table_name IN ('check_ins', 'check_in_idempotency_records', 'check_in_assignments', 'gates')
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));

        Assert.Equal(
            new[] { "check_in_assignments", "check_in_idempotency_records", "check_ins", "gates" }
                .OrderBy(x => x),
            names.OrderBy(x => x));
    }

    [AdmissionPostgresFact]
    public async Task Migration_CreatesCheckInsButNeverRecreatesTheTicketingTable()
    {
        // SQL script do chính migration của Admission sinh ra: tạo check_ins, và KHÔNG bao giờ
        // đụng tới bảng tickets (bảng này do Ticketing sở hữu qua ExcludeFromMigrations).
        // Nếu Admission tạo nhân bản thì dữ liệu vé sẽ bị tách đôi và FK trỏ nhầm bảng.
        await using var db = fixture.CreateAdmissionDb();
        var script = db.Database.GetService<IMigrator>().GenerateScript();
        // Bỏ dấu nháy để assertion không vướng khác biệt định danh có/không quote giữa
        // script idempotent (GenerateScript) và script thường (dotnet ef migrations script).
        var sql = script.Replace("\"", "", StringComparison.Ordinal);

        Assert.Contains("CREATE TABLE check_ins", sql, StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (TicketId) REFERENCES tickets (Id)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE tickets", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE tickets", sql, StringComparison.Ordinal);
    }

    [AdmissionPostgresFact]
    public async Task CheckIn_RejectsATicketThatDoesNotExist()
    {
        await using var db = fixture.CreateAdmissionDb();
        var checkIn = await NewCheckInWithGateAsync(db, Guid.NewGuid());
        db.CheckIns.Add(checkIn);

        // FK thật: một dòng check-in không thể tồn tại cho vé không có thật.
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_check_ins_tickets_TicketId", ex.InnerException?.Message ?? ex.Message,
            StringComparison.Ordinal);
    }

    [AdmissionPostgresFact]
    public async Task CheckIn_AcceptsARealTicketAndKeepsTheSeatSnapshot()
    {
        var ticketId = await SeedTicketAsync(seatLabel: "D-5", sectionId: Guid.NewGuid());

        await using (var db = fixture.CreateAdmissionDb())
        {
            var checkIn = await NewCheckInWithGateAsync(db, ticketId);
            checkIn.SeatLabel = "D-5";
            checkIn.SectionId = await ReadSectionAsync(ticketId);
            db.CheckIns.Add(checkIn);
            await db.SaveChangesAsync();
        }

        await using var verify = fixture.CreateAdmissionDb();
        var stored = await verify.CheckIns.AsNoTracking().SingleAsync();
        Assert.Equal("D-5", stored.SeatLabel);
        Assert.NotNull(stored.SectionId);
        Assert.Equal(CheckInOutcome.Accepted, stored.Outcome);
    }

    [AdmissionPostgresFact]
    public async Task CheckIn_AllowsOnlyOneAcceptedPerTicket()
    {
        var ticketId = await SeedTicketAsync();

        await using (var db = fixture.CreateAdmissionDb())
        {
            db.CheckIns.Add(await NewCheckInWithGateAsync(db, ticketId));
            await db.SaveChangesAsync();
        }

        // Quét lần hai phải bị DB chặn, không phải bị handler lo — đây là hàng rào cuối cùng
        // khi có nhiều replica hoặc race giữa hai request.
        await using var second = fixture.CreateAdmissionDb();
        second.CheckIns.Add(await NewCheckInWithGateAsync(second, ticketId));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Contains("IX_check_ins_TicketId", ex.InnerException?.Message ?? ex.Message,
            StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // Idempotency
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task Idempotency_SameKeyAndSamePayload_ReplaysTheStoredResponse()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        const string key = "key-replay";
        const string fingerprint = "fp-1";

        var first = await BeginAsync(staffId, showId, key, fingerprint, completeWith: 200);
        Assert.Equal(IdempotencyOutcome.Reserved, first.Outcome);

        var second = await BeginAsync(staffId, showId, key, fingerprint, completeWith: 200);
        Assert.Equal(IdempotencyOutcome.Replay, second.Outcome);
        Assert.True(second.FingerprintMatches);
        Assert.Equal(200, second.StatusCode);
    }

    [AdmissionPostgresFact]
    public async Task Idempotency_SameKeyButDifferentPayload_IsFlaggedAsReused()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());

        await BeginAsync(staffId, showId, "key-reuse", "fp-original", completeWith: 200);
        var other = await BeginAsync(staffId, showId, "key-reuse", "fp-different", completeWith: 200);

        Assert.Equal(IdempotencyOutcome.Replay, other.Outcome);
        // D1: cùng key + payload khác ⇒ 409 IDEMPOTENCY_KEY_REUSED, KHÔNG trả response cũ.
        Assert.False(other.FingerprintMatches);
    }

    [AdmissionPostgresFact]
    public async Task Idempotency_ConcurrentSameKey_OnlyOneRequestWins()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        var ticketA = await SeedTicketAsync();
        var ticketB = await SeedTicketAsync();

        // Cổng thật cho show: cả hai "scanner" dùng chung một cổng, và FK composite bắt buộc nó
        // phải thuộc đúng show đó.
        var gateId = Guid.Empty;
        await using (var gateDb = fixture.CreateAdmissionDb())
            gateId = (await AdmissionPostgresFixture.SeedGateAsync(gateDb, showId)).Id;

        // Hai "scanner" cùng key, cùng payload, chạy thật song song trên PostgreSQL.
        async Task<(IdempotencyOutcome Outcome, bool Accepted)> RunAsync(Guid ticketId, Guid gate)
        {
            var uow = fixture.CreateUow();
            try
            {
                await uow.BeginAsync(CancellationToken.None);
                var reservation = await new CheckInIdempotencyStore(uow)
                    .TryBeginAsync(staffId, showId, "key-race",
                        CheckInIdempotencyStore.Fingerprint(showId, gate, "token-x"), DateTime.UtcNow,
                        CancellationToken.None);
                if (reservation.Outcome == IdempotencyOutcome.Reserved)
                {
                    await using var db = fixture.CreateAdmissionDb();
                    uow.Enlist(db);
                    db.CheckIns.Add(NewCheckIn(ticketId, showId, gate, staffId));
                    await db.SaveChangesAsync();
                    await uow.CommitAsync(CancellationToken.None);
                    return (reservation.Outcome, true);
                }
                await uow.RollbackAsync(CancellationToken.None);
                return (reservation.Outcome, false);
            }
            finally
            {
                await uow.DisposeAsync();
            }
        }

        var results = await Task.WhenAll(RunAsync(ticketA, gateId), RunAsync(ticketB, gateId));

        Assert.Equal(1, results.Count(r => r.Outcome == IdempotencyOutcome.Reserved));
        Assert.Equal(1, results.Count(r => r.Accepted));
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(1, await verify.CheckIns.CountAsync());
        Assert.Equal(1, await verify.IdempotencyRecords.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task Idempotency_StoresOnlyTheHash_NotTheRawKey()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        const string rawKey = "super-secret-idempotency-key";

        await BeginAsync(staffId, showId, rawKey, "fp", completeWith: 200);

        await using var db = fixture.CreateAdmissionDb();
        var record = await db.IdempotencyRecords.AsNoTracking().SingleAsync();
        Assert.NotEqual(rawKey, record.KeyHash);
        Assert.Equal(64, record.KeyHash.Length);
        // Tái tạo được từ khóa thô (chứng minh đó đúng là hash của khóa) nhưng không lưu bản thô.
        Assert.Equal(CheckInIdempotencyStore.Hash(rawKey), record.KeyHash);
    }

    // ------------------------------------------------------------------
    // Assignment
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task Assignment_IsEffectiveOnlyBetweenValidFromAndRevocation()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        var now = DateTime.UtcNow;

        await using var db = fixture.CreateAdmissionDb();
        var store = new CheckInAssignmentStore(db);
        var organization = Guid.NewGuid();
        var gateId = (await AdmissionPostgresFixture.SeedGateAsync(db, showId)).Id;
        var assignment = await store.GrantAsync(
            new AssignmentGrantRequest(staffId, showId, gateId, organization, Guid.NewGuid(),
                "admission.checkin.execute", now.AddMinutes(-1), null), now, CancellationToken.None);

        Assert.True(await store.IsAssignedAsync(staffId, showId, gateId, now, CancellationToken.None));
        // Sai cổng / sai show: không được quét.
        Assert.False(await store.IsAssignedAsync(staffId, showId, Guid.NewGuid(), now, CancellationToken.None));
        Assert.False(await store.IsAssignedAsync(staffId, Guid.NewGuid(), gateId, now, CancellationToken.None));
        // Trước khi hiệu lực.
        Assert.False(await store.IsAssignedAsync(staffId, showId, gateId, now.AddMinutes(-5), CancellationToken.None));

        await store.RevokeAsync(assignment.Id, organization, now, CancellationToken.None);

        // D8: thu hồi có hiệu lực ngay ở lần kiểm tra kế tiếp, không chờ cache/claim hết hạn.
        Assert.False(await store.IsAssignedAsync(staffId, showId, gateId, now, CancellationToken.None));
    }

    [AdmissionPostgresFact]
    public async Task Assignment_GrantIsIdempotent_AndRevokeIsIdempotent()
    {
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        var now = DateTime.UtcNow;

        await using var db = fixture.CreateAdmissionDb();
        var store = new CheckInAssignmentStore(db);
        var organization = Guid.NewGuid();
        var gateId = (await AdmissionPostgresFixture.SeedGateAsync(db, showId)).Id;
        var request = new AssignmentGrantRequest(
            staffId, showId, gateId, organization, Guid.NewGuid(),
            "admission.checkin.execute", now.AddMinutes(-1), null);

        var first = await store.GrantAsync(request, now, CancellationToken.None);
        var second = await store.GrantAsync(request, now, CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await db.Assignments.CountAsync());

        await store.RevokeAsync(first.Id, organization, now, CancellationToken.None);
        await store.RevokeAsync(first.Id, organization, now, CancellationToken.None);   // lần hai là no-op
        Assert.Equal(1, await db.Assignments.CountAsync());

        // Thu hồi phân công thuộc tổ chức khác phải không thấy dòng đó — trả null y hệt
        // "không tồn tại", để không dò ra được phân công ngoài scope.
        Assert.Null(await store.RevokeAsync(first.Id, Guid.NewGuid(), now, CancellationToken.None));
    }

    [AdmissionPostgresFact]
    public async Task Assignment_Grant_RefusesToMoveAnAssignmentBetweenOrganizations()
    {
        // Grant tìm dòng hiện có theo (staff, show, gate) KHÔNG lọc tổ chức — nếu lọc thì hai
        // tổ chức cùng cấp sẽ tạo hai dòng, mà IsAssignedAsync không lọc tổ chức nên phân
        // công của tổ chức B vẫn mở quyền quét cho nhân viên tổ chức A. Thay vào đó phải chặn.
        var (staffId, showId) = (Guid.NewGuid(), Guid.NewGuid());
        var now = DateTime.UtcNow;
        var organizationA = Guid.NewGuid();
        var organizationB = Guid.NewGuid();

        await using var db = fixture.CreateAdmissionDb();
        var store = new CheckInAssignmentStore(db);
        var gateId = (await AdmissionPostgresFixture.SeedGateAsync(db, showId)).Id;

        var original = await store.GrantAsync(
            new AssignmentGrantRequest(
                staffId, showId, gateId, organizationB, Guid.NewGuid(),
                "admission.checkin.execute", now.AddMinutes(-1), null),
            now, CancellationToken.None);

        // Tổ chức A thử "cấp lại" vào bộ (staff, show, gate) đã thuộc tổ chức B.
        var stolen = await store.GrantAsync(
            new AssignmentGrantRequest(
                staffId, showId, gateId, organizationA, Guid.NewGuid(),
                "admission.checkin.execute", now.AddMinutes(-1), null),
            now, CancellationToken.None);

        Assert.Null(stolen);

        // Dòng gốc phải còn nguyên tổ chức B, không bị kéo sang A.
        var persisted = await db.Assignments.SingleAsync();
        Assert.Equal(organizationB, persisted.OrganizationId);
        Assert.Equal(original.Id, persisted.Id);
        Assert.Equal(1, await db.Assignments.CountAsync());
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async Task<IdempotencyReservation> BeginAsync(
        Guid staffId, Guid showId, string key, string fingerprint, int completeWith)
    {
        var uow = fixture.CreateUow();
        try
        {
            await uow.BeginAsync(CancellationToken.None);
            var store = new CheckInIdempotencyStore(uow);
            var reservation = await store.TryBeginAsync(
                staffId, showId, key, fingerprint, DateTime.UtcNow, CancellationToken.None);
            if (reservation.Outcome == IdempotencyOutcome.Reserved)
                await store.CompleteAsync(reservation.RecordId, completeWith, "{\"accepted\":true}",
                    DateTime.UtcNow, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
            return reservation;
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private async Task<Guid> SeedTicketAsync(string? seatLabel = null, Guid? sectionId = null)
    {
        var actorId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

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
        var ticket = new global::Ticketing.Ticketing.Domain.Ticket
        {
            Id = Guid.NewGuid(), OrderItemId = itemId, Ordinal = 1, ShowId = showId,
            ActorId = actorId, Status = global::Ticketing.Ticketing.Domain.TicketStatus.Issued,
            TokenVersion = 1, SeatLabel = seatLabel, SectionId = sectionId, CreatedAt = DateTime.UtcNow
        };
        ticketing.Tickets.Add(ticket);
        await ticketing.SaveChangesAsync();
        return ticket.Id;
    }

    private async Task<Guid?> ReadSectionAsync(Guid ticketId)
    {
        await using var db = fixture.CreateTicketingDb();
        return await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => t.SectionId).SingleAsync();
    }

    private static CheckIn NewCheckIn(Guid ticketId, Guid showId, Guid gateId, Guid staffId) => new()
    {
        Id = Guid.NewGuid(),
        TicketId = ticketId,
        ShowId = showId,
        GateId = gateId,
        StaffUserId = staffId,
        Outcome = CheckInOutcome.Accepted,
        CheckedInAt = DateTime.UtcNow,
        CorrelationId = "test-correlation"
    };

    /// <summary>
    /// Dòng check-in kèm cổng THẬT của show. Cố tình không có overload nào cho phép tạo
    /// check-in với <c>gateId</c> bịa: FK composite sang <c>gates</c> là thứ chứng minh ràng buộc
    /// này, và một helper tiện tay sẽ làm mất đúng điều đó.
    /// </summary>
    private static async Task<CheckIn> NewCheckInWithGateAsync(
        AdmissionDbContext db, Guid ticketId, Guid? showId = null, Guid? staffId = null)
    {
        var gate = await AdmissionPostgresFixture.SeedGateAsync(db, showId ?? Guid.NewGuid());
        return NewCheckIn(ticketId, gate.ShowId, gate.Id, staffId ?? Guid.NewGuid());
    }
}
