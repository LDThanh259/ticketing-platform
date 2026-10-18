using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Ràng buộc cổng ở tầng persistence và tầng ứng dụng — đóng khoảng trống cổng của Phase 9.
///
/// <para>Ba lớp bảo vệ, và cả ba đều cần: handler chặn request sai, FK chặn dữ liệu sai, và
/// test chứng minh lớp dưới không lỏng chỉ vì lớp trên có mặt.</para>
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class AdmissionGateTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ------------------------------------------------------------------
    // Cổng thuộc đúng một show
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task GateCodeIsUniqueWithinOneShow()
    {
        var showId = Guid.NewGuid();
        await using var db = fixture.CreateAdmissionDb();
        var gates = new GateStore(db);

        var (first, _) = await gates.CreateAsync(showId, "A", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(GateCreateOutcome.Created, first);

        // Cùng mã trong cùng show: tầng ứng dụng chặn trước, nên kết quả không phụ thuộc provider.
        var (second, duplicate) = await gates.CreateAsync(showId, "A", "Cổng A khác", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(GateCreateOutcome.CodeTaken, second);
        Assert.Null(duplicate);

        // …và unique index vẫn là chốt chặn cuối cho race hai request cùng lúc (bỏ qua tầng trên).
        db.Gates.Add(new Gate
        {
            Id = Guid.NewGuid(), ShowId = showId, Code = "A", Name = "Chen hàng",
            Status = GateStatus.Active, CreatedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [AdmissionPostgresFact]
    public async Task GateCodeIsNormalizedSoCaseCannotBypassUniqueness()
    {
        // "gate-a" và "GATE-A" là MỘT cổng với con người. Nếu không chuẩn hoá thì unique index
        // trên chuỗi sẽ cho hai dòng, và cùng một biển cổng sẽ có hai mã.
        var showId = Guid.NewGuid();
        await using var db = fixture.CreateAdmissionDb();
        var gates = new GateStore(db);

        var (outcome, _) = await gates.CreateAsync(showId, "gate-a", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(GateCreateOutcome.Created, outcome);

        var (again, _) = await gates.CreateAsync(showId, "  GATE-A  ", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        Assert.Equal(GateCreateOutcome.CodeTaken, again);
    }

    [AdmissionPostgresFact]
    public async Task TheSameGateCodeIsAllowedInTwoDifferentShows()
    {
        // Thiết kế đã chọn: danh tính cổng là (ShowId, Code). Mỗi suất diễn có bố trí cổng
        // riêng, nên "Cổng A" của suất mai và của suất tối nay là hai cổng khác nhau.
        await using var db = fixture.CreateAdmissionDb();
        var gates = new GateStore(db);

        foreach (var showId in new[] { Guid.NewGuid(), Guid.NewGuid() })
        {
            var (outcome, _) = await gates.CreateAsync(showId, "A", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
            Assert.Equal(GateCreateOutcome.Created, outcome);
        }

        Assert.Equal(2, await db.Gates.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task CheckInRowCannotPointAtAGateOfAnotherShow()
    {
        // FK composite (GateId, ShowId): sửa tay dữ liệu cũng không lách được.
        var ticketId = await SeedTicketAsync();

        await using (var seed = fixture.CreateAdmissionDb())
            await AdmissionPostgresFixture.SeedGateAsync(seed, Guid.NewGuid(), "A");

        await using var db = fixture.CreateAdmissionDb();
        var gate = await db.Gates.AsNoTracking().FirstAsync();
        db.CheckIns.Add(NewCheckIn(ticketId, Guid.NewGuid(), gate.Id, Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_check_ins_gates_GateId_ShowId", ex.InnerException?.Message ?? ex.Message,
            StringComparison.Ordinal);
    }

    [AdmissionPostgresFact]
    public async Task AssignmentRowCannotPointAtAGateOfAnotherShow()
    {
        await using (var seed = fixture.CreateAdmissionDb())
            await AdmissionPostgresFixture.SeedGateAsync(seed, Guid.NewGuid(), "A");

        await using var db = fixture.CreateAdmissionDb();
        var gate = await db.Gates.AsNoTracking().FirstAsync();
        db.Assignments.Add(new CheckInAssignment
        {
            Id = Guid.NewGuid(),
            StaffUserId = Guid.NewGuid(),
            ShowId = Guid.NewGuid(),          // khác ShowId của cổng
            GateId = gate.Id,
            OrganizationId = Guid.NewGuid(),
            Permission = AdmissionPermissions.CheckInExecute,
            ValidFrom = DateTime.UtcNow.AddMinutes(-1),
            GrantedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_check_in_assignments_gates_GateId_ShowId", ex.InnerException?.Message ?? ex.Message,
            StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // Tra cổng: dùng ở CẢ HAI luồng
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task Resolve_DistinguishesUsableForeignMissingAndDeactivatedGates()
    {
        var showId = Guid.NewGuid();
        var otherShowId = Guid.NewGuid();
        await using var db = fixture.CreateAdmissionDb();
        var gates = new GateStore(db);

        var (_, active) = await gates.CreateAsync(showId, "A", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        var (_, inactive) = await gates.CreateAsync(showId, "B", "Cổng B", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        var (_, foreign) = await gates.CreateAsync(otherShowId, "A", "Cổng A", Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);
        await gates.SetStatusAsync(inactive!.Id, GateStatus.Inactive, Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);

        Assert.Equal(GateLookup.Usable, await gates.ResolveAsync(showId, active!.Id, CancellationToken.None));
        Assert.Equal(GateLookup.Inactive, await gates.ResolveAsync(showId, inactive!.Id, CancellationToken.None));
        Assert.Equal(GateLookup.OtherShow, await gates.ResolveAsync(showId, foreign!.Id, CancellationToken.None));
        Assert.Equal(GateLookup.NotFound, await gates.ResolveAsync(showId, Guid.NewGuid(), CancellationToken.None));
    }

    // ------------------------------------------------------------------
    // Lịch sử đối soát: không xoá được cổng đã dùng
    // ------------------------------------------------------------------

    [AdmissionPostgresFact]
    public async Task AGateWithCheckInHistoryCannotBeHardDeleted()
    {
        // Không có endpoint xoá, nhưng "không có endpoint" không phải ràng buộc toàn vẹn:
        // một script sửa dữ liệu vẫn xoá được nếu FK cho phép. FK Restrict mới là ràng buộc.
        var ticketId = await SeedTicketAsync();
        var gateId = Guid.Empty;

        await using (var db = fixture.CreateAdmissionDb())
        {
            var gate = await AdmissionPostgresFixture.SeedGateAsync(db, Guid.NewGuid(), "A");
            gateId = gate.Id;
            db.CheckIns.Add(NewCheckIn(ticketId, gate.ShowId, gate.Id, Guid.NewGuid()));
            await db.SaveChangesAsync();
        }

        await using var attack = fixture.CreateAdmissionDb();
        attack.Gates.Remove(await attack.Gates.SingleAsync(g => g.Id == gateId));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => attack.SaveChangesAsync());

        Assert.Contains("FK_check_ins_gates_GateId_ShowId", ex.InnerException?.Message ?? ex.Message,
            StringComparison.Ordinal);

        // Và dòng lịch sử vẫn còn nguyên sau khi thao tác xoá bị từ chối.
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(1, await verify.CheckIns.CountAsync());
    }

    [AdmissionPostgresFact]
    public async Task DeactivatingAGateKeepsItsCheckInHistoryReadable()
    {
        // Vô hiệu hoá là cách ngừng dùng cổng, không phải cách xoá: đối soát "cổng A đã cho
        // qua bao nhiêu người" phải trả lời được sau khi cổng đóng.
        var ticketId = await SeedTicketAsync();
        var gateId = Guid.Empty;
        var showId = Guid.Empty;

        await using (var db = fixture.CreateAdmissionDb())
        {
            var gate = await AdmissionPostgresFixture.SeedGateAsync(db, Guid.NewGuid(), "A");
            gateId = gate.Id;
            showId = gate.ShowId;
            db.CheckIns.Add(NewCheckIn(ticketId, showId, gateId, Guid.NewGuid()));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateAdmissionDb())
            await new GateStore(db).SetStatusAsync(gateId, GateStatus.Inactive, Guid.NewGuid(), DateTime.UtcNow, CancellationToken.None);

        await using var verify = fixture.CreateAdmissionDb();
        var history = await verify.CheckIns.AsNoTracking().Where(c => c.GateId == gateId).ToListAsync();
        Assert.Single(history);
        Assert.Equal(showId, history[0].ShowId);
        Assert.Equal(GateStatus.Inactive,
            await verify.Gates.AsNoTracking().Where(g => g.Id == gateId).Select(g => g.Status).SingleAsync());
    }

    [Fact]
    public void NormalizeCode_TrimsAndUppercases()
    {
        Assert.Equal("GATE-A", GateStore.NormalizeCode("  gate-a  "));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static CheckIn NewCheckIn(Guid ticketId, Guid showId, Guid gateId, Guid staffId) => new()
    {
        Id = Guid.NewGuid(),
        TicketId = ticketId,
        ShowId = showId,
        GateId = gateId,
        StaffUserId = staffId,
        Outcome = CheckInOutcome.Accepted,
        CheckedInAt = DateTime.UtcNow
    };

    private async Task<Guid> SeedTicketAsync()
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
            TokenVersion = 1, CreatedAt = DateTime.UtcNow
        };
        ticketing.Tickets.Add(ticket);
        await ticketing.SaveChangesAsync();
        return ticket.Id;
    }
}
