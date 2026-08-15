using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Api.Migrations;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class MigrationRunnerTests
{
    [Fact]
    public void LoadEmbeddedMigrations_ContainsFoundationScript()
    {
        var scripts = MigrationRunner.LoadEmbeddedMigrations();

        Assert.Contains(scripts, s => s.Version == "V000");
        Assert.Contains(scripts, s => s.Sql.Contains("CREATE TABLE IF NOT EXISTS sessions", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scripts, s => s.Sql.Contains("CREATE TABLE IF NOT EXISTS outbox_messages", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(scripts, s => s.Sql.Contains("CREATE TABLE IF NOT EXISTS audit_logs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ApplyAsync_IsIdempotent_WhenPostgresAvailable()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? Environment.GetEnvironmentVariable("PG_CONNECTION_STRING");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // CI sets this; local developers can skip without Postgres.
            return;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString
            })
            .Build();

        var runner = new MigrationRunner(configuration, NullLogger<MigrationRunner>.Instance);

        await runner.ApplyAsync();
        await runner.ApplyAsync();
    }
}
