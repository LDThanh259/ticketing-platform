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
///
/// <para>Lớp này hạ migration xuống rồi apply lại, nên nó phá trạng thái schema mà các lớp
/// khác trong collection đang dùng. Vì vậy mỗi test **tự dựng lại** schema trước khi bắt đầu và
/// sau khi kết thúc (qua <see cref="AdmissionPostgresFixture.EnsureSchemaAsync"/>), và không
/// để lại dữ liệu trùng với ràng buộc FK của migration kế tiếp. Nhờ vậy một test rollback
/// hỏng không kéo cả collection xuống theo.</para>
/// </summary>
[Collection(AdmissionPostgresCollection.Name)]
public sealed class AdmissionMigrationRollbackTests(AdmissionPostgresFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionPostgresFixture>
{
    public async Task InitializeAsync()
    {
        await fixture.EnsureSchemaAsync();
        await fixture.ResetAsync();
    }

    public Task DisposeAsync() => fixture.EnsureSchemaAsync();

    [AdmissionPostgresFact]
    public async Task Down_IsRefusedWhileCheckInHistoryExists()
    {
        var ticketId = await SeedTicketAsync();
        await using (var db = fixture.CreateAdmissionDb())
        {
            var gate = await AdmissionPostgresFixture.SeedGateAsync(db, Guid.NewGuid());
            db.CheckIns.Add(new Domain.CheckIn
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                ShowId = gate.ShowId,
                GateId = gate.Id,
                StaffUserId = Guid.NewGuid(),
                Outcome = Domain.CheckInOutcome.Accepted,
                CheckedInAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using var migrate = fixture.CreateAdmissionDb();
        var ex = await Assert.ThrowsAsync<PostgresException>(
            () => migrate.Database.GetService<IMigrator>().MigrateAsync("0"));

        // Dừng ở guard đầu tiên gặp phải: bảng `gates` còn dòng (chính cổng đã dùng để quét),
        // và hạ nó xuống sẽ tạo ra trạng thái mà lần apply sau không gỡ lại được. Cả hai guard
        // (gates còn dòng, và check-in/assignment còn dòng) đều nằm trong chính Down.
        Assert.Contains("Refusing to drop the \"gates\" table", ex.Message, StringComparison.Ordinal);

        // Và bảng vẫn còn nguyên sau khi lệnh rollback thất bại.
        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(1, await verify.CheckIns.CountAsync());
        Assert.NotEmpty(await verify.Database.GetAppliedMigrationsAsync());
    }

    [AdmissionPostgresFact]
    public async Task Down_IsRefusedWhileCheckInHistoryExistsEvenAfterGateRowsAreCleared()
    {
        // Guard sâu hơn của lịch sử. Sau khi có FK composite thì "còn check_in nhưng hết cổng"
        // không còn là trạng thái tự nhiên nữa — nên phải hạ bước 2 trước (gỡ FK), dọn cổng,
        // rồi mới tới được chỗ mà guard "không xoá lịch sử" thực sự phải chặn.
        var ticketId = await SeedTicketAsync();
        await using (var db = fixture.CreateAdmissionDb())
        {
            var gate = await AdmissionPostgresFixture.SeedGateAsync(db, Guid.NewGuid());
            db.CheckIns.Add(new Domain.CheckIn
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                ShowId = gate.ShowId,
                GateId = gate.Id,
                StaffUserId = Guid.NewGuid(),
                Outcome = Domain.CheckInOutcome.Accepted,
                CheckedInAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using (var step2Down = fixture.CreateAdmissionDb())
            await step2Down.Database.GetService<IMigrator>()
                .MigrateAsync(AdmissionMigrationFixture.GatesTableMigration);
        await ExecuteRawAsync("DELETE FROM gates");

        await using var migrate = fixture.CreateAdmissionDb();
        var ex = await Assert.ThrowsAsync<PostgresException>(
            () => migrate.Database.GetService<IMigrator>().MigrateAsync("0"));

        // Guard nằm trong chính Down: có lịch sử cửa thì rollback dừng lại và nói rõ đường lùi
        // an toàn, thay vì xoá sạch rồi mới phát hiện.
        Assert.Contains("Refusing to drop Admission tables", ex.Message, StringComparison.Ordinal);

        await using var verify = fixture.CreateAdmissionDb();
        Assert.Equal(1, await verify.CheckIns.CountAsync());

        // KHÔNG dọn lịch sử ở đây. Để nguyên trạng thái "còn check-in nhưng hết cổng" là
        // chính là thứ khiến migration kế tiếp dừng — và đó là bằng chứng rằng guard đang
        // hoạt động, không phải rác cần dọn. Fixture tự dựng lại schema ở Initialize/Dispose
        // nên trạng thái này không lan sang test khác.
    }

    private async Task ExecuteRawAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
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
            WHERE table_schema = 'public'
              AND table_name IN ('check_ins', 'check_in_idempotency_records', 'check_in_assignments', 'gates')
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
