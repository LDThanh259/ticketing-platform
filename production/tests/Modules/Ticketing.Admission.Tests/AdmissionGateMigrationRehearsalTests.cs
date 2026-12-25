using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Ticketing.Admission.Persistence;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Database scratch RIENG cho diễn tập migration: <c>ticketing_admission_migration_test</c>.
/// Tách khỏi <c>ticketing_admission_test</c> vì diễn tập cần dừng migration ở trạng thái
/// TRƯỚC khi có bảng gate, còn bộ test còn lại cần trạng thái ĐÃ có bảng gate.
/// </summary>
public sealed class AdmissionMigrationFixture : IAsyncLifetime
{
    public const string PreGateMigration = "20261002120000_InitialAdmissionSchema";

    /// <summary>Bước 1 của rollout: tạo bảng <c>gates</c>, chưa siết FK.</summary>
    public const string GatesTableMigration = "20261002154325_AddAdmissionGates";

    /// <summary>Bước 2 của rollout: siết FK. Đây là bước dừng nếu lịch sử còn trỏ tới cổng chưa có.</summary>
    public const string GateForeignKeysMigration = "20261002154326_AddCheckInGateForeignKeys";

    public string ConnectionString { get; } = new NpgsqlConnectionStringBuilder(
        AdmissionPostgresFixture.Resolve()) { Database = "ticketing_admission_migration_test" }
        .ConnectionString;

    public string TestConnectionString => new NpgsqlConnectionStringBuilder(ConnectionString)
    {
        MaxPoolSize = 20
    }.ConnectionString;

    public BookingDbContext CreateBookingDb() =>
        new(new DbContextOptionsBuilder<BookingDbContext>().UseNpgsql(TestConnectionString).Options);

    public TicketingDbContext CreateTicketingDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>().UseNpgsql(TestConnectionString).Options);

    public AdmissionDbContext CreateAdmissionDb() =>
        new(new DbContextOptionsBuilder<AdmissionDbContext>().UseNpgsql(TestConnectionString).Options);

    public async Task InitializeAsync()
    {
        if (!AdmissionPostgresFixture.ProbeAvailable()) return;
        await EnsureDatabaseExistsAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>
    /// Đưa database về đúng trạng thái "trước khi có bảng gate" rồi ghi dữ liệu lịch sử có
    /// thật. Xoá cả schema chứ không chỉ TRUNCATE: cần migration ở trạng thái CHƯA apply,
    /// mà TRUNCATE không gỡ được migration đã apply.
    /// </summary>
    public async Task ResetToPreGateStateAsync()
    {
        await using (var connection = new NpgsqlConnection(TestConnectionString))
        {
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", connection);
            await drop.ExecuteNonQueryAsync();
        }

        // Đúng thứ tự production: Booking → Ticketing → Admission.
        await using (var booking = CreateBookingDb())
            await booking.Database.MigrateAsync();
        await using (var ticketing = CreateTicketingDb())
            await ticketing.Database.MigrateAsync();
        await using (var admission = CreateAdmissionDb())
            await admission.Database.GetService<IMigrator>().MigrateAsync(PreGateMigration);
    }

    public async Task<long> CountAsync(string table)
    {
        await using var connection = new NpgsqlConnection(TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
        return (long)(await command.ExecuteScalarAsync() ?? (object)0L);
    }

    public async Task<bool> HasTableAsync(string table)
    {
        await using var connection = new NpgsqlConnection(TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @name)",
            connection);
        command.Parameters.AddWithValue("name", table);
        return (bool)(await command.ExecuteScalarAsync() ?? false);
    }

    public async Task<IReadOnlyList<string>> AppliedMigrationsAsync()
    {
        await using var db = CreateAdmissionDb();
        return (await db.Database.GetAppliedMigrationsAsync()).ToArray();
    }

    private async Task EnsureDatabaseExistsAsync()
    {
        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var database = builder.Database;
        builder.Database = "postgres";

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        check.Parameters.AddWithValue("name", (object)database);
        if (await check.ExecuteScalarAsync() is not null) return;

        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", connection);
        await create.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// Diễn tập migration cổng trên PostgreSQL scratch với dữ liệu lịch sử có thật.
///
/// <para>Ba câu hỏi mà prompt yêu cầu phải có bằng chứng, không phải lập luận:</para>
/// <list type="number">
/// <item>Migration có làm mất hay sửa lịch sử không? (không, và test chứng minh từng dòng)</item>
/// <item>Migration có tự bịa ownership cho dữ liệu cũ không? (không, và nó DỪNG thay vì bịa)</item>
/// <item>Rollback có an toàn không? (có guard, và lịch sử vẫn còn)</item>
/// </list>
///
/// <para>Đây là DB scratch riêng, không phải <c>ticketing_dev</c> hay DB dùng chung.</para>
/// </summary>
[Collection(AdmissionMigrationCollection.Name)]
public sealed class AdmissionGateMigrationRehearsalTests(AdmissionMigrationFixture fixture)
    : IAsyncLifetime, IClassFixture<AdmissionMigrationFixture>
{
    private Guid _showId;
    private Guid _ticketId;
    private Guid _checkInId;
    private Guid _assignmentId;
    private Guid _gateId;

    public async Task InitializeAsync()
    {
        await fixture.ResetToPreGateStateAsync();
        (_showId, _ticketId, _gateId) = await SeedHistoryAsync();
        _checkInId = await ReadOnlyAsync("SELECT \"Id\" FROM check_ins LIMIT 1") is { } c
            ? Guid.Parse(c) : Guid.Empty;
        _assignmentId = await ReadOnlyAsync("SELECT \"Id\" FROM check_in_assignments LIMIT 1") is { } a
            ? Guid.Parse(a) : Guid.Empty;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [AdmissionPostgresFact]
    public async Task Step1_CreatesTheGateTable_WithoutInventingAnyGate()
    {
        await MigrateToGateTableAsync();

        Assert.True(await fixture.HasTableAsync("gates"));
        // Bảng có sẵn để backfill, nhưng RỖNG: không có cổng nào được tự sinh từ lịch sử.
        Assert.Equal(0, await fixture.CountAsync("gates"));
        Assert.Equal(1, await fixture.CountAsync("check_ins"));
        Assert.Equal(1, await fixture.CountAsync("check_in_assignments"));
    }

    [AdmissionPostgresFact]
    public async Task Step2_RefusesToGuessOwnership_WhenHistoryPointsAtGatesThatDoNotExist()
    {
        // Cặp (ShowId, GateId) trong lịch sử KHÔNG đủ để bịa ra một cổng: không biết tên cổng,
        // không biết tổ chức, không biết còn dùng hay không. Migration phải dừng và nói rõ.
        await MigrateToGateTableAsync();

        await using var db = fixture.CreateAdmissionDb();
        var ex = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.GetService<IMigrator>().MigrateAsync());

        Assert.Contains("Refusing to add gate foreign keys", ex.Message, StringComparison.Ordinal);
        Assert.Contains("does NOT invent gate rows", ex.Message, StringComparison.Ordinal);

        // Bước 1 vẫn còn nguyên (đó là chỗ để backfill), bước 2 chưa apply, lịch sử không đổi.
        Assert.True(await fixture.HasTableAsync("gates"));
        Assert.DoesNotContain(
            (await fixture.AppliedMigrationsAsync()),
            m => m.Contains("AddCheckInGateForeignKeys", StringComparison.Ordinal));
        Assert.Equal(1, await fixture.CountAsync("check_ins"));
        Assert.Equal(1, await fixture.CountAsync("check_in_assignments"));
    }

    [AdmissionPostgresFact]
    public async Task Step2_SucceedsAfterTheOperatorBackfillsTheGatesTheyActuallyUsed()
    {
        // Giả lập đúng thông báo của migration: người vận hành tự provision đúng những cổng
        // Operations thật sự đã dùng, rồi chạy lại bước 2.
        await MigrateToGateTableAsync();
        await InsertGateAsync();

        await using var db = fixture.CreateAdmissionDb();
        await db.Database.GetService<IMigrator>().MigrateAsync();

        // Lịch sử KHÔNG bị sửa, KHÔNG bị xoá, KHÔNG bị đổi cổng.
        Assert.Equal(1, await fixture.CountAsync("check_ins"));
        Assert.Equal(1, await fixture.CountAsync("check_in_assignments"));
        Assert.Equal(_checkInId, await GuidFieldAsync("check_ins", "Id"));
        Assert.Equal(_assignmentId, await GuidFieldAsync("check_in_assignments", "Id"));
        Assert.Equal(_gateId, await GuidFieldAsync("check_ins", "GateId"));
        Assert.Equal(_gateId, await GuidFieldAsync("check_in_assignments", "GateId"));
        Assert.Equal(_showId, await GuidFieldAsync("check_ins", "ShowId"));

        // Cổng do CON NGƯỜI cung cấp, không phải do migration suy ra.
        Assert.Equal(1, await fixture.CountAsync("gates"));
    }

    [AdmissionPostgresFact]
    public async Task Down_RefusesToDropGatesThatStillHaveRows_AndHistorySurvivesEitherWay()
    {
        await MigrateToGateTableAsync();
        await InsertGateAsync();
        await using (var db = fixture.CreateAdmissionDb())
            await db.Database.GetService<IMigrator>().MigrateAsync();

        // Hạ cấp khi cổng còn dòng: dừng. Nếu cho chạy, lần apply lại sau đó sẽ tạo bảng gates
        // RỖNG còn lịch sử vẫn trỏ tới cổng không còn — roll-forward gãy ngay.
        await using (var down = fixture.CreateAdmissionDb())
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(
                () => down.Database.GetService<IMigrator>().MigrateAsync(AdmissionMigrationFixture.PreGateMigration));
            Assert.Contains("Refusing to drop the \"gates\" table", ex.Message, StringComparison.Ordinal);
        }

        // Hạ từng bước theo thứ tự ngược, như lệnh rollback thật: bước 2 gỡ FK trước.
        await using (var step2Down = fixture.CreateAdmissionDb())
            await step2Down.Database.GetService<IMigrator>()
                .MigrateAsync(AdmissionMigrationFixture.GatesTableMigration);

        // Dọn cổng (quyết định vận hành) rồi hạ cấp được — và lịch sử VẪN còn nguyên.
        await using (var connection = new NpgsqlConnection(fixture.TestConnectionString))
        {
            await connection.OpenAsync();
            await using var delete = new NpgsqlCommand("DELETE FROM gates", connection);
            await delete.ExecuteNonQueryAsync();
        }

        await using (var down = fixture.CreateAdmissionDb())
            await down.Database.GetService<IMigrator>().MigrateAsync(AdmissionMigrationFixture.PreGateMigration);

        Assert.False(await fixture.HasTableAsync("gates"));
        Assert.Equal(1, await fixture.CountAsync("check_ins"));
        Assert.Equal(1, await fixture.CountAsync("check_in_assignments"));
        Assert.Equal(_gateId, await GuidFieldAsync("check_ins", "GateId"));
    }

    [AdmissionPostgresFact]
    public async Task Up_OnAnEmptyDatabase_JustCreatesTheGateTable()
    {
        // Đường happy path của clean deploy: không có lịch sử thì không có gì để backfill, và
        // migration KHÔNG tự sinh cổng nào (cổng phải do Operations provision).
        await fixture.ResetToPreGateStateAsync();

        await using var db = fixture.CreateAdmissionDb();
        await db.Database.GetService<IMigrator>().MigrateAsync();

        Assert.True(await fixture.HasTableAsync("gates"));
        Assert.Equal(0, await fixture.CountAsync("gates"));
        Assert.Equal(0, await fixture.CountAsync("check_ins"));
    }

    private async Task MigrateToGateTableAsync()
    {
        await using var db = fixture.CreateAdmissionDb();
        await db.Database.GetService<IMigrator>().MigrateAsync(AdmissionMigrationFixture.GatesTableMigration);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>
    /// Ghi dữ liệu lịch sử có thật: một vé đã quét và một phân công, cùng trỏ tới một
    /// <c>gateId</c> mà bảng <c>gates</c> (chưa tồn tại) không biết.
    /// </summary>
    private async Task<(Guid ShowId, Guid TicketId, Guid GateId)> SeedHistoryAsync()
    {
        var actorId = Guid.NewGuid();
        var showId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();
        var gateId = Guid.NewGuid();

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

        await using (var ticketing = fixture.CreateTicketingDb())
        {
            ticketing.Tickets.Add(new global::Ticketing.Ticketing.Domain.Ticket
            {
                Id = ticketId, OrderItemId = itemId, Ordinal = 1, ShowId = showId,
                ActorId = actorId, Status = global::Ticketing.Ticketing.Domain.TicketStatus.Issued,
                TokenVersion = 1, CreatedAt = DateTime.UtcNow
            });
            await ticketing.SaveChangesAsync();
        }

        // Seed the pre-gate schema with SQL because the current EF model now includes the
        // later SourceEventId column. This rehearsal intentionally stops before that migration.
        await using (var connection = new NpgsqlConnection(fixture.TestConnectionString))
        {
            await connection.OpenAsync();
            await using var checkIn = new NpgsqlCommand("""
                INSERT INTO check_ins
                    ("Id", "TicketId", "ShowId", "GateId", "StaffUserId", "SeatLabel", "SectionId",
                     "Outcome", "CheckedInAt", "CorrelationId")
                VALUES (@id, @ticketId, @showId, @gateId, @staffId, NULL, NULL, 'Accepted', @checkedInAt, 'rehearsal')
                """, connection);
            checkIn.Parameters.AddWithValue("id", Guid.NewGuid());
            checkIn.Parameters.AddWithValue("ticketId", ticketId);
            checkIn.Parameters.AddWithValue("showId", showId);
            checkIn.Parameters.AddWithValue("gateId", gateId);
            checkIn.Parameters.AddWithValue("staffId", actorId);
            checkIn.Parameters.AddWithValue("checkedInAt", DateTime.UtcNow.AddHours(-2));
            await checkIn.ExecuteNonQueryAsync();

            // Cùng lý do: model EF hiện tại có thêm EventMemberId của migration sau.
            var grantedAt = DateTime.UtcNow.AddHours(-3);
            await using var assignment = new NpgsqlCommand("""
                INSERT INTO check_in_assignments
                    ("Id", "StaffUserId", "ShowId", "GateId", "OrganizationId", "Permission",
                     "ValidFrom", "GrantedBy", "CreatedAt", "UpdatedAt")
                VALUES (@id, @staffId, @showId, @gateId, @orgId, @permission, @at, @staffId, @at, @at)
                """, connection);
            assignment.Parameters.AddWithValue("id", Guid.NewGuid());
            assignment.Parameters.AddWithValue("staffId", actorId);
            assignment.Parameters.AddWithValue("showId", showId);
            assignment.Parameters.AddWithValue("gateId", gateId);
            assignment.Parameters.AddWithValue("orgId", Guid.NewGuid());
            assignment.Parameters.AddWithValue("permission", global::Ticketing.Admission.Application.AdmissionPermissions.CheckInExecute);
            assignment.Parameters.AddWithValue("at", grantedAt);
            await assignment.ExecuteNonQueryAsync();
        }

        return (showId, ticketId, gateId);
    }

    /// <summary>Bước (2) trong rollout: con người provision cổng thật, sau khi bảng đã tồn tại.</summary>
    private async Task InsertGateAsync()
    {
        await using var admission = fixture.CreateAdmissionDb();
        admission.Gates.Add(new global::Ticketing.Admission.Domain.Gate
        {
            Id = _gateId,
            ShowId = _showId,
            Code = "A",
            Name = "Cổng A",
            Status = global::Ticketing.Admission.Domain.GateStatus.Active,
            CreatedBy = Guid.NewGuid(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await admission.SaveChangesAsync();
    }

    private async Task<Guid> GuidFieldAsync(string table, string column)
    {
        await using var connection = new NpgsqlConnection(fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT \"{column}\" FROM {table} LIMIT 1", connection);
        return (Guid)(await command.ExecuteScalarAsync() ?? Guid.Empty);
    }

    private async Task<string?> ReadOnlyAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.TestConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }
}

/// <summary>Diễn tập migration dùng database riêng, không tranh với bộ test Admission thường.</summary>
[CollectionDefinition(Name)]
public sealed class AdmissionMigrationCollection
{
    public const string Name = "admission-migration-rehearsal";
}
