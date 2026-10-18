using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ticketing.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Tests;

public sealed class PostgresTransactionRetryFactAttribute : FactAttribute
{
    public PostgresTransactionRetryFactAttribute()
    {
        if (PostgresTransactionRetryTests.CanConnect()) return;

        if (string.Equals(Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES") == "1")
        {
            throw new InvalidOperationException(
                "PostgreSQL is required for this test, but the configured connection is unavailable.");
        }

        Skip = "PostgreSQL is unavailable; this is not production evidence.";
    }
}

public sealed class PostgresTransactionRetryTests
{
    [PostgresTransactionRetryFact]
    public async Task RealPostgresDeadlock_RetriesTheAbortedTransactionInANewScope()
    {
        var connectionString = ResolveConnectionString();
        var table = "retry_deadlock_" + Guid.NewGuid().ToString("N");
        var blockerApplicationName = "retry_deadlock_blocker_" + Guid.NewGuid().ToString("N");
        var blockerConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            ApplicationName = blockerApplicationName
        }.ConnectionString;
        var probe = new DeadlockProbe();
        await using (var setup = new NpgsqlConnection(connectionString))
        {
            await setup.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE TABLE \"{table}\" (\"Id\" integer PRIMARY KEY)", setup);
            await create.ExecuteNonQueryAsync();
            await using var createOutbox = new NpgsqlCommand(
                $"CREATE TABLE \"{table}_outbox\" (\"Id\" integer PRIMARY KEY)", setup);
            await createOutbox.ExecuteNonQueryAsync();
            await using var seed = new NpgsqlCommand($"INSERT INTO \"{table}\" VALUES (1), (2)", setup);
            await seed.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddSingleton(probe);
        services.AddScoped(_ => new DeadlockOperation(connectionString, table, probe));
        await using var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        Task<int>? retry = null;
        Task? blocker = null;
        var providerEffectCount = 0;
        try
        {
            retry = SettleThenApplyProviderEffectAsync();
            await probe.FirstLock.Task.WaitAsync(TimeSpan.FromSeconds(10));
            blocker = HoldSecondRowThenRequestFirstAsync(blockerConnectionString, table, probe);
            await probe.SecondLock.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await WaitForLockWaitAsync(connectionString, blockerApplicationName, TimeSpan.FromSeconds(10));
            probe.AllowSecondLock.TrySetResult(true);

            var result = await retry.WaitAsync(TimeSpan.FromSeconds(10));
            await blocker.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(2, result);
            Assert.Equal(2, probe.Attempts);
            Assert.Equal(1, providerEffectCount);
            await using var verify = new NpgsqlConnection(connectionString);
            await verify.OpenAsync();
            await using var outboxCount = new NpgsqlCommand($"SELECT COUNT(*) FROM \"{table}_outbox\"", verify);
            Assert.Equal(1L, (long)(await outboxCount.ExecuteScalarAsync())!);
        }
        finally
        {
            probe.AllowSecondLock.TrySetResult(true);
            if (retry is not null)
                try { await retry.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
            if (blocker is not null)
                try { await blocker.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
            await using var cleanup = new NpgsqlConnection(connectionString);
            await cleanup.OpenAsync();
            await using var drop = new NpgsqlCommand(
                $"DROP TABLE IF EXISTS \"{table}_outbox\"; DROP TABLE IF EXISTS \"{table}\"", cleanup);
            await drop.ExecuteNonQueryAsync();
        }

        async Task<int> SettleThenApplyProviderEffectAsync()
        {
            var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<DeadlockOperation, int>(
                scopeFactory,
                operation => operation.ExecuteAsync(),
                "test.real_postgres_deadlock",
                NullLogger.Instance,
                CancellationToken.None);
            Interlocked.Increment(ref providerEffectCount);
            return result;
        }
    }

    internal static string ResolveConnectionString() =>
        Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=localhost;Port=5433;Database=ticketing_test;Username=postgres;Password=postgres";

    internal static bool CanConnect()
    {
        try
        {
            using var connection = new NpgsqlConnection(ResolveConnectionString());
            connection.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    [Theory]
    [InlineData(PostgresErrorCodes.DeadlockDetected)]
    [InlineData(PostgresErrorCodes.SerializationFailure)]
    public async Task TransientTransactionFailure_RetriesInANewScope(string sqlState)
    {
        var probe = new RetryProbe(sqlState);
        var services = new ServiceCollection();
        services.AddSingleton(probe);
        services.AddScoped<RetryOperation>();
        await using var provider = services.BuildServiceProvider();

        var result = await PostgresTransactionRetry.ExecuteInFreshScopeAsync<RetryOperation, int>(
            provider.GetRequiredService<IServiceScopeFactory>(),
            operation => operation.ExecuteAsync(),
            "test.retry",
            NullLogger.Instance,
            CancellationToken.None);

        Assert.Equal(3, result);
        Assert.Equal(3, probe.Attempts);
    }

    private sealed class RetryProbe(string sqlState)
    {
        public int Attempts { get; private set; }

        public Task<int> ExecuteAsync()
        {
            Attempts++;
            if (Attempts < 3)
                throw new PostgresException("transient transaction error", "ERROR", "ERROR", sqlState);
            return Task.FromResult(Attempts);
        }
    }

    private sealed class RetryOperation(RetryProbe probe)
    {
        public Task<int> ExecuteAsync() => probe.ExecuteAsync();
    }

    private static async Task HoldSecondRowThenRequestFirstAsync(
        string connectionString, string table, DeadlockProbe probe)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockRowAsync(connection, transaction, table, 2);
        probe.SecondLock.TrySetResult(true);
        await LockRowAsync(connection, transaction, table, 1);
        await transaction.CommitAsync();
    }

    private static async Task WaitForLockWaitAsync(
        string connectionString, string applicationName, TimeSpan timeout)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE application_name = @applicationName " +
            "AND wait_event_type = 'Lock' AND state = 'active')", connection);
        command.Parameters.AddWithValue("applicationName", applicationName);

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if ((bool)(await command.ExecuteScalarAsync())!)
                return;

            await Task.Delay(25);
        }

        throw new TimeoutException(
            $"PostgreSQL never reported the blocker transaction waiting on a lock (application_name={applicationName}).");
    }

    private static async Task LockRowAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string table, int id)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT \"Id\" FROM \"{table}\" WHERE \"Id\" = @id FOR UPDATE", connection, transaction);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteScalarAsync();
    }

    private sealed class DeadlockProbe
    {
        public int Attempts;
        public TaskCompletionSource<bool> FirstLock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SecondLock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> AllowSecondLock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class DeadlockOperation(string connectionString, string table, DeadlockProbe probe)
    {
        public async Task<int> ExecuteAsync()
        {
            var attempt = Interlocked.Increment(ref probe.Attempts);
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var timeout = new NpgsqlCommand(
                "SET LOCAL deadlock_timeout = '10ms'", connection, transaction))
                await timeout.ExecuteNonQueryAsync();
            await LockRowAsync(connection, transaction, table, 1);
            if (attempt == 1)
            {
                probe.FirstLock.TrySetResult(true);
                await probe.AllowSecondLock.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            await LockRowAsync(connection, transaction, table, 2);
            await using (var outbox = new NpgsqlCommand(
                $"INSERT INTO \"{table}_outbox\" (\"Id\") VALUES (1)", connection, transaction))
                await outbox.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            return attempt;
        }
    }
}
