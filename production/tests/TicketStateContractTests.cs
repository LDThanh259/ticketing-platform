using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auditing;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Booking.Infrastructure.Services;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

// `Ticketing.Ticketing.Domain` được using ở trên nên định danh `Ticketing` bị chặn trong
// file này; alias tường minh cho domain của Booking.
using BookingDomain = global::Ticketing.Booking.Domain;

namespace Ticketing.Api.Tests;

/// <summary>
/// Prompt 6 — contract Ticketing → Admission.
///
/// <para>Hai phần: (1) lớp đọc trả đúng trạng thái vé mà không lộ PII; (2) điểm serialize D11
/// thật sự serialize trên PostgreSQL, tức thu hồi của Ticketing phải chờ tới khi quét vé của
/// Admission commit — nếu không, vé vừa vào cổng vừa bị thu hồi là chuyện chỉ còn chờ đến
/// cao điểm.</para>
/// </summary>
public sealed class TicketStateReaderTests
{
    [Fact]
    public async Task Reader_ReportsIssuedWithTheSeatSnapshot()
    {
        await using var db = NewDb();
        var sectionId = Guid.NewGuid();
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(),
            OrderItemId = Guid.NewGuid(),
            Ordinal = 1,
            ShowId = Guid.NewGuid(),
            ActorId = Guid.NewGuid(),
            Status = TicketStatus.Issued,
            TokenVersion = 1,
            SeatLabel = "B-7",
            SectionId = sectionId,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var snapshot = await new TicketStateReader(db).GetSnapshotAsync(db.Tickets.Single().Id);

        Assert.NotNull(snapshot);
        Assert.Equal(TicketState.Issued, snapshot!.State);
        Assert.Equal("B-7", snapshot.SeatLabel);
        Assert.Equal(sectionId, snapshot.SectionId);
        Assert.Equal(1, snapshot.TokenVersion);
    }

    [Fact]
    public async Task Reader_ReportsRevoked()
    {
        await using var db = NewDb();
        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            OrderItemId = Guid.NewGuid(),
            Ordinal = 1,
            ShowId = Guid.NewGuid(),
            ActorId = Guid.NewGuid(),
            Status = TicketStatus.Revoked,
            TokenVersion = 2,
            RevokedAt = DateTime.UtcNow,
            RevokeReason = TicketRevoker.PaymentRefundedReason,
            CreatedAt = DateTime.UtcNow
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var snapshot = await new TicketStateReader(db).GetSnapshotAsync(ticket.Id);

        Assert.Equal(TicketState.Revoked, snapshot!.State);
        Assert.Equal(2, snapshot.TokenVersion);
    }

    [Fact]
    public async Task Reader_ReturnsNullSeatWithoutGuessingGaFromIt()
    {
        // Vé GA và vé reserved cũ chưa có snapshot đều cho seatLabel = null. Contract KHÔNG
        // có trường nào phân biệt hai trường hợp — check-in chỉ được hiển thị ghế khi có
        // giá trị, tuyệt đối không coi null là "GA".
        await using var db = NewDb();
        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            OrderItemId = Guid.NewGuid(),
            Ordinal = 1,
            ShowId = Guid.NewGuid(),
            ActorId = Guid.NewGuid(),
            Status = TicketStatus.Issued,
            TokenVersion = 1,
            CreatedAt = DateTime.UtcNow
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();

        var snapshot = await new TicketStateReader(db).GetSnapshotAsync(ticket.Id);

        Assert.Null(snapshot!.SeatLabel);
        Assert.Null(snapshot.SectionId);
    }

    [Fact]
    public async Task Reader_ReturnsNullForAnUnknownTicket()
    {
        await using var db = NewDb();
        Assert.Null(await new TicketStateReader(db).GetSnapshotAsync(Guid.NewGuid()));
    }

    [Fact]
    public void Snapshot_TypeCarriesNoPersonalOrPaymentData()
    {
        // Guard chống "thêm PII sau này": danh sách thuộc tính công khai của contract phải
        // đúng bằng những gì Prompt 6 cho phép.
        Assert.Equal(
            new[] { "EventName", "RevokedAt", "SeatLabel", "SectionId", "ShowId", "ShowStartAt", "State", "TicketId", "TokenVersion", "VenueName" },
            typeof(TicketStateSnapshot).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    private static TicketingDbContext NewDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}

/// <summary>Điểm serialize D11 trên PostgreSQL thật, dùng đúng đường thu hồi của Ticketing.</summary>
[Collection(TicketingPostgresCollection.Name)]
public sealed class TicketStateGuardPostgresTests(TicketPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<TicketPostgresFixture>
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [PostgresFact]
    public async Task Revoke_WaitsForTheScanTransactionToReleaseTheTicketRow()
    {
        var (orderId, ticketId) = await SeedIssuedTicketAsync();

        // "Scanner" giữ khóa: bắt đầu transaction, khoá vé, rồi cố tình chưa commit.
        await using var scanUow = fixture.CreateUow();
        await scanUow.BeginAsync(CancellationToken.None);
        var guard = new TicketStateGuard();
        var held = await guard.LockAsync(scanUow, ticketId);
        Assert.NotNull(held);
        Assert.Equal(TicketState.Issued, held!.State);

        // Refund chạy song song phải DỪNG ở cùng điểm serialize.
        var revokeTask = Task.Run(() => RevokeAsync(orderId));
        var finishedEarly = await Task.WhenAny(revokeTask, Task.Delay(TimeSpan.FromMilliseconds(600))) == revokeTask;
        Assert.False(finishedEarly);   // chưa được commit ⇒ thu hồi phải chờ

        await scanUow.CommitAsync(CancellationToken.None);
        var result = await revokeTask.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(1, result.Revoked);
        Assert.Equal(TicketStatus.Revoked, await ReadStatusAsync(ticketId));
    }

    [PostgresFact]
    public async Task Guard_SeesTheStateThatWonTheRace_EvenWhenTheScanStartedEarlier()
    {
        var (orderId, ticketId) = await SeedIssuedTicketAsync();
        var revoked = await RevokeAsync(orderId);
        Assert.Equal(1, revoked.Revoked);

        // Quét vé bắt đầu SAU khi thu hồi commit: phải thấy vé đã thu hồi, không phải Issued cũ.
        await using var scanUow = fixture.CreateUow();
        await scanUow.BeginAsync(CancellationToken.None);
        try
        {
            var snapshot = await new TicketStateGuard().LockAsync(scanUow, ticketId);
            Assert.Equal(TicketState.Revoked, snapshot!.State);
            Assert.Equal(2, snapshot.TokenVersion);
        }
        finally
        {
            await scanUow.RollbackAsync(CancellationToken.None);
        }
    }

    [PostgresFact]
    public async Task Guard_ReturnsNullForAnUnknownTicket()
    {
        await using var scanUow = fixture.CreateUow();
        await scanUow.BeginAsync(CancellationToken.None);
        try
        {
            Assert.Null(await new TicketStateGuard().LockAsync(scanUow, Guid.NewGuid()));
        }
        finally
        {
            await scanUow.RollbackAsync(CancellationToken.None);
        }
    }

    // ------------------------------------------------------------------

    private async Task<(Guid OrderId, Guid TicketId)> SeedIssuedTicketAsync()
    {
        var actorId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        await using (var booking = fixture.CreateBookingDb())
        {
            var holdId = Guid.NewGuid();
            booking.Holds.Add(new BookingDomain.Hold
            {
                Id = holdId, ShowId = showId, ActorId = actorId,
                Status = BookingDomain.HoldStatus.Active,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5)
            });
            booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new BookingDomain.Order
            {
                Id = orderId, HoldId = holdId, ActorId = actorId,
                Status = BookingDomain.OrderStatus.Paid, AmountMinor = 12500, Currency = "VND",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15), CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                PaidAt = DateTime.UtcNow.AddMinutes(-1)
            }));
            booking.OrderItems.Add(new BookingDomain.OrderItem
            {
                Id = itemId, OrderId = orderId, TicketTypeId = Guid.NewGuid(),
                UnitPriceMinor = 12500, Quantity = 1
            });
            await booking.SaveChangesAsync();
        }

        await using (var ticketing = fixture.CreateTicketingDb())
        {
            var ticket = new Ticket
            {
                Id = Guid.NewGuid(), OrderItemId = itemId, Ordinal = 1, ShowId = showId,
                ActorId = actorId, Status = TicketStatus.Issued, TokenVersion = 1,
                SeatLabel = "C-14", SectionId = Guid.NewGuid(), CreatedAt = DateTime.UtcNow
            };
            ticketing.Tickets.Add(ticket);
            await ticketing.SaveChangesAsync();
            return (orderId, ticket.Id);
        }
    }

    private async Task<TicketRevocationResult> RevokeAsync(Guid orderId)
    {
        await using var ticketing = fixture.CreateTicketingDb();
        await using var booking = fixture.CreateBookingDb();
        var uow = fixture.CreateUow();
        // D15: test này không bật Admission nên "vé nào đã vào cổng" là tập rỗng, và audit không cần
        // ghi thật — đường ghi thật được kiểm ở Ticketing.Admission.Tests.
        var revoker = new TicketRevoker(
            ticketing, new OrderTicketingReader(booking, uow), uow,
            new EmptyAcceptedTicketLookup(),
            new UnavailableAuditLogWriter(NullLogger<UnavailableAuditLogWriter>.Instance),
            new InMemoryInboxRepository(),
            NullLogger<TicketRevoker>.Instance);
        try
        {
            return await revoker.RevokeOrderAsync(
                orderId, TicketRevoker.PaymentRefundedReason, CancellationToken.None);
        }
        finally
        {
            await uow.DisposeAsync();
        }
    }

    private async Task<TicketStatus> ReadStatusAsync(Guid ticketId)
    {
        await using var db = fixture.CreateTicketingDb();
        return await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId).Select(t => t.Status).SingleAsync();
    }
}
