using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Migration <c>AddOrderBuyerConsent</c> phải chạy được trên schema ĐÃ CÓ order — đây là
/// nơi quyết định nullability, nên phải kiểm bằng chứng thật chứ không chỉ bằng code.
///
/// Kịch bản: dựng schema ở migration InitialBookingSchema (chưa có cột buyer), chèn
/// dữ liệu order cũ bằng SQL thô, rồi migrate lên bản mới nhất.
/// Dùng database riêng <c>ticketing_booking_migration_test</c> — không đụng vào
/// database của fixture public API (nếu không, EnsureDeleted sẽ xoá schema của test khác).
/// </summary>
public class BookingBuyerConsentMigrationTests(ITestOutputHelper output) : IAsyncLifetime
{
    private string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_test;Username=postgres;Password=postgres")
    {
        Database = "ticketing_booking_migration_test",
        Pooling = false
    }.ConnectionString;

    private const string LegacyMigration = "20260823121358_InitialBookingSchema";

    private const string insertSql = """
        INSERT INTO "orders"
          ("Id","HoldId","ActorId","Status","AmountMinor","Currency","ExpiresAt","CreatedAt",
           "TicketSubtotalMinor","PlatformFeeMinor","PlatformFeeRefundedMinor","VatOnFeeMinor",
           "BuyerTotalMinor","FeeBearer","FeePolicyId","FeePolicyVersion",
           "BuyerFullName","BuyerEmail","BuyerPhone","TermsAccepted","TermsVersion","TermsAcceptedAt")
        VALUES (@id,@holdId,@actorId,'PendingPayment',250000,'VND',@now,@now,
                250000,0,0,0,250000,'Organizer','a4f13f63-8128-4cbe-a3df-4cb173ff1c20',0,
                @fullName,@email,@phone,@termsAccepted,@termsVersion,@termsAcceptedAt)
        """;

    private static readonly Guid ShowId = Guid.Parse("5f9c4e2a-6b3d-4f5e-9a1c-2b8d4e6f7a30");
    private static readonly Guid ActorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    public async Task InitializeAsync()
    {
        await using var db = new BookingDbContext(Options());
        await db.Database.EnsureDeletedAsync();
        await EnsureDatabaseExistsAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private DbContextOptions<BookingDbContext> Options() =>
        new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options;

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var dbName = builder.Database;
        builder.Database = "postgres";

        await using var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", conn);
        check.Parameters.AddWithValue("name", (object)(dbName ?? throw new InvalidOperationException(
            "ConnectionString phải có Database=... để test này biết tạo database nào.")));
        if (await check.ExecuteScalarAsync() is null)
        {
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", conn);
            await create.ExecuteNonQueryAsync();
        }
    }

    private static async Task<Guid> SeedLegacyOrderAsync(BookingDbContext db)
    {
        var holdId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        db.Holds.Add(new Hold
        {
            Id = holdId, ShowId = ShowId, ActorId = ActorId,
            Status = HoldStatus.Converted, ExpiresAt = now.AddMinutes(15), CreatedAt = now
        });
        await db.SaveChangesAsync();

        // Chèn bằng SQL thô để CHẮC CHẮN dòng này không có buyer/consent — đúng như
        // dữ liệu do phiên bản cũ ghi ra.
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "orders" ("Id","HoldId","ActorId","Status","AmountMinor","Currency","ExpiresAt","CreatedAt")
            VALUES ({0},{1},{2},'PendingPayment',250000,'VND',{3},{3})
            """,
            Guid.NewGuid(), holdId, ActorId, now);
        return holdId;
    }

    [Fact]
    public async Task Migration_AppliesCleanly_OverLegacyOrders_LeavingThemNull()
    {
        await using var db = new BookingDbContext(Options());
        var migrator = db.GetService<IMigrator>();

        // 1. Xuống bản cũ — chưa có cột buyer/consent.
        await migrator.MigrateAsync(LegacyMigration);
        await SeedLegacyOrderAsync(db);

        // 2. Lên bản mới nhất — đây mới là bước cần bảo vệ.
        await migrator.MigrateAsync();

        // 3. Dòng cũ phải sống sót và có NULL ở cả 6 cột (không bị bịa dữ liệu).
        var order = await db.Orders.AsNoTracking().SingleAsync();
        Assert.Null(order.BuyerFullName);
        Assert.Null(order.BuyerEmail);
        Assert.Null(order.BuyerPhone);
        Assert.Null(order.TermsAccepted);
        Assert.Null(order.TermsVersion);
        Assert.Null(order.TermsAcceptedAt);
        output.WriteLine("legacy order survived migration with all-NULL buyer/consent");
    }

    [Fact]
    public async Task Constraint_RejectsHalfFilledRow_AndTermsAcceptedFalse()
    {
        await using var ctx = new BookingDbContext(Options());
        await ctx.GetService<IMigrator>().MigrateAsync();

        var holdId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        ctx.Holds.Add(new Hold
        {
            Id = holdId, ShowId = ShowId, ActorId = ActorId,
            Status = HoldStatus.Converted, ExpiresAt = now.AddMinutes(15), CreatedAt = now
        });
        await ctx.SaveChangesAsync();

        // Nửa vời: có buyer + termsVersion nhưng thiếu TermsAcceptedAt -> phải bị DB chặn.
        await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(
            holdId, now, "Nguyen Van A", "a@example.test", "0900123456", true, "2026-01", null));

        // termsAccepted = FALSE -> cấm, vì handler không bao giờ tạo order như vậy.
        await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(
            holdId, now, "Nguyen Van A", "a@example.test", "0900123456", false, "2026-01", now));

        // Đủ cả hai -> hợp lệ.
        await InsertAsync(holdId, now, "Nguyen Van A", "a@example.test", "0900123456", true, "2026-01", now);
        Assert.Equal(1, await ctx.Orders.CountAsync());
    }

    [Fact]
    public async Task Constraint_RejectsConsentThatIsNullWhileEverythingElseIsPresent()
    {
        await using var ctx = new BookingDbContext(Options());
        await ctx.GetService<IMigrator>().MigrateAsync();

        var holdId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        ctx.Holds.Add(new Hold
        {
            Id = holdId, ShowId = ShowId, ActorId = ActorId,
            Status = HoldStatus.Converted, ExpiresAt = now.AddMinutes(15), CreatedAt = now
        });
        await ctx.SaveChangesAsync();

        // Buyer + version + timestamp đều có, chỉ thiếu consent (NULL).
        //
        // Với biểu thức `"TermsAccepted" = TRUE`, phép so sánh NULL = TRUE cho NULL, cả
        // nhánh (b) lẫn nhánh (a) đều không FALSE, mà PostgreSQL coi CHECK là THỎA khi
        // kết quả khác FALSE -> dòng lọt qua. Test này vỡ với `= TRUE` và xanh với
        // `IS TRUE`, nên nó giữ đúng lỗ mà reviewer nêu.
        await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(
            holdId, now, "Nguyen Van A", "a@example.test", "0900123456", null, "2026-01", now));

        // Chứng minh chỉ một dòng hợp lệ tồn tại sau khi các trường hợp xấu bị chặn.
        Assert.Equal(0, await ctx.Orders.CountAsync());
    }

    private async Task InsertAsync(
        Guid holdId, DateTime now, string fullName, string email, string phone,
        bool? termsAccepted, string termsVersion, DateTime? termsAcceptedAt)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(insertSql, conn);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("holdId", holdId);
        cmd.Parameters.AddWithValue("actorId", ActorId);
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("fullName", fullName);
        cmd.Parameters.AddWithValue("email", email);
        cmd.Parameters.AddWithValue("phone", phone);
        cmd.Parameters.AddWithValue("termsAccepted",
            termsAccepted.HasValue ? termsAccepted.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("termsVersion", termsVersion);
        cmd.Parameters.AddWithValue("termsAcceptedAt",
            termsAcceptedAt.HasValue ? termsAcceptedAt.Value : DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}
