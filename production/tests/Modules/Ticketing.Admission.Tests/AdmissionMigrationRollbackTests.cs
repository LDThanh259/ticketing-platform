using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Prompt 7 — hành vi rollback của migration Admission trên PostgreSQL thật.
///
/// <para>Yêu cầu của prompt: "kiểm tra riêng rằng rollback destructive bị chặn hoặc yêu cầu
/// roll-forward khi còn vé/check-in, không xóa dữ liệu production". Test chạy trên database
/// scratch <c>ticketing_admission_test</c>, không đụng dữ liệu thật.</para>
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class AdmissionMigrationRollbackTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public async Task DisposeAsync()
    {
        // Luôn trả schema về trạng thái đã apply: test cuối có thể đã hạ cấp.
        await using var db = fixture.CreateAdmissionDb();
        await db.Database.MigrateAsync();
    }

    [AdmissionPostgresFact]
    public async Task Down_IsRefusedWhileCheckInHistoryExists()
    {
        var ticketId = await SeedTicketAsync();
        await using (var db = fixture.CreateAdmissionDb())
        {
            db.CheckIns.Add(new Domain.CheckIn
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                ShowId = Guid.NewGuid(),
                GateId = Guid.NewGuid(),
                StaffUserId = Guid.NewGuid(),
                Outcome = Domain.CheckInOutcome.Accepted,
                CheckedInAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var migrate = fixture.CreateAdmissionDb();
        var ex = await Assert.ThrowsAsync<PostgresException>(
            () => migrate.Database.GetService<IMigrator>().MigrateAsync("0"));

        // Guard nằm trong chính Down: có lịch sử cửa thì rollback dừng lại và nói rõ đường lùi
        // an toàn, thay vì xoá sạch rồi mới phát hiện.
        Assert.Contains("Refusing to drop Admission tables", ex.Message, StringComparison.Ordinal);

        // Và bảng vẫn còn nguyên sau khi lệnh rollback thất bại.
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(1, await verify.CheckIns.CountAsync());
        Assert.NotEmpty(await verify.Database.GetAppliedMigrationsAsync());
    }

    [AdmissionPostgresFact]
    public async Task Down_RunsOnAnEmptyDatabase()
    {
        // DB scratch rỗng: rollback phải chạy được, để rehearsal/reset CI dùng được.
        await using var db = fixture.CreateAdmissionDb();
        var migrator = db.Database.GetService<IMigrator>();
        var admissionMigration = (await db.Database.GetAppliedMigrationsAsync())
            .Single(m => m.Contains("InitialAdmissionSchema", StringComparison.Ordinal));

        await migrator.MigrateAsync("0");    // hạ hết về rỗng

        await using var verify = fixture.CreateAdmissionDb();
        // Lưu ý: mọi DbContext trong cùng database dùng CHUNG bảng __EFMigrationsHistory, nên
        // sau khi hạ, các dòng của Booking/Ticketing vẫn còn — đúng như mong muốn, rollback của
        // Admission không đụng schema module khác.
        Assert.DoesNotContain(admissionMigration, await verify.Database.GetAppliedMigrationsAsync());

        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT COUNT(*) FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name IN ('check_ins', 'check_in_idempotency_records', 'check_in_assignments')
            """, connection);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync() ?? (object)0L));
    }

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
