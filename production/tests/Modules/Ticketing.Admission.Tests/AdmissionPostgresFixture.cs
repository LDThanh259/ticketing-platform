using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// PostgreSQL riêng cho Admission: database <c>ticketing_admission_test</c>, migrate theo
/// ĐÚNG thứ tự production (Booking → Ticketing → Admission) vì <c>check_ins</c> có FK sang
/// <c>tickets</c>.
///
/// <para>Chạy: bật Docker postgres rồi đặt <c>TEST_POSTGRES</c>, ví dụ
/// <c>Host=localhost;Port=5433;Database=ticketing_admission_test;Username=postgres;Password=postgres</c>.
/// Không kết nối được thì test báo SKIPPED (không silent pass) và KHÔNG tính là evidence.</para>
/// </summary>
public sealed class AdmissionPostgresFixture : IAsyncLifetime
{
    private static readonly Lazy<bool> Probe = new(() => CanConnect(Resolve()));

    public string ConnectionString { get; } = Resolve();

    public bool Available => Probe.Value;

    public static bool ProbeAvailable() => Probe.Value;

    public static string Resolve() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? Environment.GetEnvironmentVariable("TICKETING_ADMISSION_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_admission_test;Username=postgres;Password=postgres";

    /// <summary>
    /// Connection string cho test, giới hạn pool xuống 60.
    ///
    /// <para>Lý do: container PostgreSQL local để <c>max_connections = 100</c>. Test "100 máy
    /// quét đồng thời" mở 100 request cùng lúc; nếu pool không giới hạn, Npgsql cố mở đúng 100
    /// connection vật lý và chạm trần của server ⇒ <c>53300 too many clients</c>, tức test đỏ vì
    /// hạn tầng hạ tầng chứ không phải vì logic. Giới hạn pool khiến phần dư xếp hàng chờ
    /// connection, và 100 request vẫn chạy đồng thời như thiết kế.</para>
    ///
    /// <para>Test tải thật với nhiều replica là gate staging (Prompt 14), không phải gate local.</para>
    /// </summary>
    public string TestConnectionString => new NpgsqlConnectionStringBuilder(ConnectionString)
    {
        MaxPoolSize = 60
    }.ConnectionString;

    public async Task InitializeAsync()
    {
        if (!Available) return;
        await EnsureDatabaseExistsAsync();
        await EnsureSchemaAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>
    /// Đưa schema về trạng thái "đã apply hết migration", và **tự lành** nếu không được.
    ///
    /// <para><b>Vì sao phải tự lành.</b> Lớp test rollback cố ý hạ migration xuống rồi apply
    /// lại. Nếu một test hỏng giữa chừng — hoặc hạ cấp thành công rồi để lại dữ liệu mà
    /// migration kế tiếp không apply nổi — thì DB scratch đứng ở trạng thái nửa vời, và mọi
    /// test khác trong collection đỏ theo. Trước đây phải drop database thủ công mới chạy
    /// lại được; điều đó khiến "chạy lại suite" trở thành việc thủ công và che mất lỗi thật.
    /// Ở đây: thử migrate trước, thất bại thì dựng lại schema từ đầu.</para>
    ///
    /// <para>Chỉ đụng database scratch của test.</para>
    /// </summary>
    public async Task EnsureSchemaAsync()
    {
        try
        {
            await MigrateAllAsync();
        }
        catch
        {
            // Lần thứ hai mà vẫn hỏng thì ném ra như bình thường — nuốt lỗi sẽ che mất sự cố.
            await RebuildSchemaAsync();
            await MigrateAllAsync();
        }
    }

    private async Task MigrateAllAsync()
    {
        // Đúng thứ tự production: Booking (order_items) → Ticketing (tickets) → Admission.
        await using (var booking = CreateBookingDb())
            await booking.Database.MigrateAsync();
        await using (var ticketing = CreateTicketingDb())
            await ticketing.Database.MigrateAsync();
        await using (var admission = CreateAdmissionDb())
            await admission.Database.MigrateAsync();
    }

    /// <summary>Xoá toàn bộ schema Admission rồi dựng lại từ migration đầu tiên.</summary>
    private async Task RebuildSchemaAsync()
    {
        await using var connection = new NpgsqlConnection(TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", connection);
        await command.ExecuteNonQueryAsync();
    }

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(TestConnectionString).Options);

    public TicketingDbContext CreateTicketingDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(TestConnectionString).Options);

    public AdmissionDbContext CreateAdmissionDb() =>
        new(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(TestConnectionString).Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = TestConnectionString
            })
            .Build());

    /// <summary>
    /// Tạo một cổng thật cho <paramref name="showId"/>. Bắt buộc về mặt kỹ thuật: cả
    /// <c>check_ins</c> và <c>check_in_assignments</c> đều có FK composite sang <c>gates</c>, nên
    /// dòng lịch sử/ phân công với <c>gateId</c> bịa ra sẽ bị PostgreSQL từ chối.
    /// </summary>
    /// <param name="code">Mã cổng; mặc định tự sinh để không đụng unique (ShowId, Code).</param>
    public static async Task<Gate> SeedGateAsync(
        AdmissionDbContext db, Guid showId, string? code = null, GateStatus status = GateStatus.Active)
    {
        var gate = new Gate
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            Code = code ?? $"G{Guid.NewGuid().ToString("N")[..8]}",
            Name = "Cổng kiểm thử",
            Status = status,
            CreatedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Gates.Add(gate);
        await db.SaveChangesAsync();
        return gate;
    }

    /// <summary>Xoá dữ liệu test, FK-safe; mỗi test tự seed lại từ đầu.</summary>
    public async Task ResetAsync()
    {
        if (!Available) return;

        await using var connection = new NpgsqlConnection(TestConnectionString);
        await connection.OpenAsync();
        // gates đứng trước vì cả check_ins và check_in_assignments đang có FK composite
        // trỏ tới nó — TRUNCATE ... CASCADE xử lý được, nhưng liệt kê tường minh hơn là để
        // lỡ thêm bảng con mới thì thấy ngay chỗ phải cập nhật.
        await using var command = new NpgsqlCommand(
            """
            TRUNCATE TABLE "check_ins", "check_in_idempotency_records", "check_in_assignments",
                             "gates", "tickets", "order_item_seat_allocations", "order_items", "orders",
                             "holds", "hold_items"
            RESTART IDENTITY CASCADE;
            """,
            connection);
        await command.ExecuteNonQueryAsync();
    }

    private static bool CanConnect(string connectionString)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 2, Database = "postgres" };
            using var connection = new NpgsqlConnection(builder.ConnectionString);
            connection.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var database = builder.Database ?? "ticketing_admission_test";
        builder.Database = "postgres";

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        check.Parameters.AddWithValue("name", (object)database);
        if (await check.ExecuteScalarAsync() is not null) return;

        var escaped = database.Replace("\"", "\"\"");
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{escaped}\"", connection);
        await create.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// <see cref="FactAttribute"/> cho test cần PostgreSQL thật. Không kết nối được thì runner báo
/// <c>Skipped</c> — KHÔNG phải passed, KHÔNG silent return, và không được tính là evidence.
/// </summary>
public sealed class AdmissionPostgresFactAttribute : FactAttribute
{
    public AdmissionPostgresFactAttribute()
    {
        if (!AdmissionPostgresFixture.ProbeAvailable())
        {
            Skip = "SKIPPED: PostgreSQL không khả dụng — set TEST_POSTGRES hoặc bật Docker để chạy " +
                  "test check-in thật (không tính là evidence khi skip).";
        }
    }
}

/// <summary>Tất cả test PostgreSQL của Admission dùng chung MỗT database và TRUNCATE trước mỗi
/// test, nên phải cùng collection — nếu không xUnit chạy song song và xoá dữ liệu của nhau.</summary>
[CollectionDefinition(Name)]
public sealed class AdmissionPostgresCollection
{
    public const string Name = "admission-postgres";
}
