using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// SQL thật của ca soát vé gắn bản ghi nhân sự: migration index mới, khóa theo bản ghi nhân sự
/// giữa cấp ca và tin thu hồi, mốc thu hồi sớm nhất ghi bằng UPDATE có điều kiện, so sánh thời
/// gian ở độ chính xác micro giây của Postgres.
/// </summary>
public sealed class AdmissionShiftPostgresTests
{
    [PostgresFact]
    public async Task ShiftWrites_KeepEarliestRevoke_WaitForMemberLock_AndIgnoreSubMicroseconds()
    {
        var databaseName = $"admission_shift_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(PaymentPostgresFixture.Resolve()) { Database = databaseName, Pooling = false };
        var adminConnection = new NpgsqlConnectionStringBuilder(connection.ConnectionString) { Database = "postgres" };
        await using var admin = new NpgsqlConnection(adminConnection.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin))
            await create.ExecuteNonQueryAsync();
        AdmissionDbContext Db() => new(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(connection.ConnectionString).Options);

        try
        {
            var (show, staff, org) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var gate = Guid.NewGuid();
            // Đúng thứ tự production: Admission có FK sang vé và đơn.
            var cs = connection.ConnectionString;
            await using (var inventory = new global::Ticketing.Inventory.Infrastructure.Persistence.InventoryDbContext(
                new DbContextOptionsBuilder<global::Ticketing.Inventory.Infrastructure.Persistence.InventoryDbContext>().UseNpgsql(cs).Options))
                await inventory.Database.MigrateAsync();
            await using (var booking = new global::Ticketing.Booking.Infrastructure.Persistence.BookingDbContext(
                new DbContextOptionsBuilder<global::Ticketing.Booking.Infrastructure.Persistence.BookingDbContext>().UseNpgsql(cs).Options))
                await booking.Database.MigrateAsync();
            await using (var tickets = new global::Ticketing.Ticketing.Persistence.TicketingDbContext(
                new DbContextOptionsBuilder<global::Ticketing.Ticketing.Persistence.TicketingDbContext>().UseNpgsql(cs).Options))
                await tickets.Database.MigrateAsync();
            await using (var db = Db())
            {
                await db.Database.MigrateAsync();
                db.Gates.Add(new Gate
                {
                    Id = gate, ShowId = show, Code = "G1", Name = "Cổng", Status = GateStatus.Active,
                    CreatedBy = Guid.NewGuid(), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            // Mốc có phần lẻ dưới micro giây: lưu xong đọc lại vẫn phải coi là cùng yêu cầu.
            var t0 = new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc).AddTicks(1234567);
            var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
            AssignmentGrantRequest Request(Guid member) => new(staff, show, gate, org, Guid.NewGuid(),
                AdmissionPermissions.CheckInExecute, t0, t0.AddDays(1), EventMemberId: member);

            Guid original;
            await using (var db = Db())
                original = (await new CheckInAssignmentStore(db).GrantAsync(Request(first), t0, default))!.Id;
            await using (var db = Db())
                Assert.Equal(original, (await new CheckInAssignmentStore(db).GrantAsync(Request(first), t0, default))!.Id);

            // Cấp lại theo bản ghi mới: ca cũ đóng bằng UPDATE có điều kiện, ca mới là dòng riêng.
            Guid regranted;
            await using (var db = Db())
                regranted = (await new CheckInAssignmentStore(db).GrantAsync(Request(second), t0.AddHours(3), default))!.Id;
            Assert.NotEqual(original, regranted);

            // Tin thu hồi bản ghi cũ lúc t0+1h đến sau: lùi mốc về sớm hơn; tin muộn hơn không đổi gì.
            await using (var db = Db())
            {
                var store = new CheckInAssignmentStore(db);
                Assert.Equal(1, await store.ApplyEventMemberChangeAsync(first, false, null, t0.AddHours(1), t0.AddHours(4), default));
                Assert.Equal(0, await store.ApplyEventMemberChangeAsync(first, false, null, t0.AddHours(2), t0.AddHours(4), default));
            }
            await using (var db = Db())
                Assert.Equal(t0.AddHours(1), (await db.Assignments.SingleAsync(a => a.Id == original)).RevokedAt!.Value, TimeSpan.FromMilliseconds(1));

            // Khóa theo bản ghi nhân sự: tin thu hồi chờ tới khi transaction cấp ca commit.
            await using var holder = Db();
            await using var tx = await holder.Database.BeginTransactionAsync();
            await new CheckInAssignmentStore(holder).LockEventMemberAsync(second, default);
            var revoke = Task.Run(async () =>
            {
                await using var db = Db();
                return await new CheckInAssignmentStore(db).ApplyEventMemberChangeAsync(second, false, null, t0.AddHours(5), t0.AddHours(5), default);
            });
            await Task.Delay(500);
            Assert.False(revoke.IsCompleted);
            await tx.CommitAsync();
            Assert.Equal(1, await revoke.WaitAsync(TimeSpan.FromSeconds(10)));

            // Thu hồi thủ công cũng đi qua UPDATE có điều kiện và trả đúng mốc đã ghi.
            await using (var db = Db())
            {
                var store = new CheckInAssignmentStore(db);
                var third = await store.GrantAsync(Request(Guid.NewGuid()), t0.AddHours(6), default);
                var revoked = await store.RevokeAsync(third!.Id, org, t0.AddHours(7), default);
                Assert.Equal(t0.AddHours(7), revoked!.RevokedAt!.Value, TimeSpan.FromMilliseconds(1));
                Assert.Equal(t0.AddHours(7), (await store.RevokeAsync(third.Id, org, t0.AddHours(8), default))!.RevokedAt!.Value, TimeSpan.FromMilliseconds(1));
            }

            await using (var db = Db())
            {
                var plan = string.Join('\n', await db.Database
                    .SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_check_in_assignments_event_member'")
                    .ToListAsync());
                Assert.Contains("\"EventMemberId\" IS NOT NULL", plan);
                Assert.DoesNotContain("RevokedAt", plan);
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
