using Microsoft.Extensions.Configuration;
using Npgsql;
using Ticketing.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// NEN_TANG-005 — CrossModuleUnitOfWork trạng thái:
/// không rollback sau commit (no-op), commit/rollback lặp là no-op,
/// dispose sau commit không throw và giữ nguyên dữ liệu đã commit.
/// Integration Postgres — bỏ qua nếu không có DB.
/// </summary>
public sealed class CrossModuleUnitOfWorkTests
{
    private static string GetConnectionString() =>
        (Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres")
        + ";Maximum Pool Size=10";

    private static bool IsPostgresAvailable()
    {
        try { using var conn = new NpgsqlConnection(GetConnectionString()); conn.Open(); return true; }
        catch { return false; }
    }

    private static IConfiguration BuildConfig() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = GetConnectionString()
        })
        .Build();

    [Fact]
    public async Task Commit_ThenRollbackOrSecondCommit_AreNoOps_AndRowPersists()
    {
        if (!IsPostgresAvailable()) return;

        var table = $"uow_state_test_{Guid.NewGuid():N}";
        var uow = new CrossModuleUnitOfWork(BuildConfig());

        await using var control = new NpgsqlConnection(GetConnectionString());
        await control.OpenAsync();
        await CreateTableAsync(control, table);

        try
        {
            var dbNow = await uow.BeginAsync(CancellationToken.None);
            Assert.Equal(DateTimeKind.Utc, dbNow.Kind);
            Assert.False(uow.IsCompleted);
            Assert.NotNull(uow.Connection);
            Assert.NotNull(uow.Transaction);

            await using (var insert = new NpgsqlCommand($"INSERT INTO {table} (value) VALUES (1);", uow.Connection, uow.Transaction))
            {
                await insert.ExecuteNonQueryAsync();
            }

            await uow.CommitAsync(CancellationToken.None);
            Assert.True(uow.IsCompleted);
            Assert.Null(uow.Transaction);

            // Rollback SAU commit phải là no-op, không throw, không xoá dữ liệu.
            await uow.RollbackAsync(CancellationToken.None);
            Assert.True(uow.IsCompleted);

            // Commit lặp lại là no-op.
            await uow.CommitAsync(CancellationToken.None);

            // Dispose sau commit không throw.
            await uow.DisposeAsync();

            Assert.Equal(1, await CountRowsAsync(control, table));
        }
        finally
        {
            await DropTableAsync(control, table);
        }
    }

    [Fact]
    public async Task Rollback_RemovesRow_AndDoubleRollback_IsNoOp()
    {
        if (!IsPostgresAvailable()) return;

        var table = $"uow_state_test_{Guid.NewGuid():N}";
        var uow = new CrossModuleUnitOfWork(BuildConfig());

        await using var control = new NpgsqlConnection(GetConnectionString());
        await control.OpenAsync();
        await CreateTableAsync(control, table);

        try
        {
            await uow.BeginAsync(CancellationToken.None);

            await using (var insert = new NpgsqlCommand($"INSERT INTO {table} (value) VALUES (1);", uow.Connection, uow.Transaction))
            {
                await insert.ExecuteNonQueryAsync();
            }

            await uow.RollbackAsync(CancellationToken.None);
            Assert.False(uow.IsCompleted);

            // Rollback lặp lại là no-op.
            await uow.RollbackAsync(CancellationToken.None);
            await uow.DisposeAsync();

            Assert.Equal(0, await CountRowsAsync(control, table));
        }
        finally
        {
            await DropTableAsync(control, table);
        }
    }

    private static async Task CreateTableAsync(NpgsqlConnection conn, string table)
    {
        await using var cmd = new NpgsqlCommand($"CREATE TABLE {table} (value integer NOT NULL);", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task DropTableAsync(NpgsqlConnection conn, string table)
    {
        await using var cmd = new NpgsqlCommand($"DROP TABLE IF EXISTS {table};", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountRowsAsync(NpgsqlConnection conn, string table)
    {
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM {table};", conn);
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result);
    }
}