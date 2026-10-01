using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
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

    public async Task InitializeAsync()
    {
        if (!Available) return;
        await EnsureDatabaseExistsAsync();

        // Đúng thứ tự production: Booking (order_items) → Ticketing (tickets) → Admission.
        await using (var booking = CreateBookingDb())
            await booking.Database.MigrateAsync();
        await using (var ticketing = CreateTicketingDb())
            await ticketing.Database.MigrateAsync();
        await using (var admission = CreateAdmissionDb())
            await admission.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(ConnectionString).Options);

    public TicketingDbContext CreateTicketingDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(ConnectionString).Options);

    public AdmissionDbContext CreateAdmissionDb() =>
        new(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(ConnectionString).Options);

    public ICrossModuleUnitOfWork CreateUow() =>
        new CrossModuleUnitOfWork(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = ConnectionString
            })
            .Build());

    /// <summary>Xoá dữ liệu test, FK-safe; mỗi test tự seed lại từ đầu.</summary>
    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            TRUNCATE TABLE "check_ins", "check_in_idempotency_records", "check_in_assignments",
                             "tickets", "order_item_seat_allocations", "order_items", "orders",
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
