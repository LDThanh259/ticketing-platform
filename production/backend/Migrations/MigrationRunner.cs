using System.Reflection;
using System.Text.RegularExpressions;
using Npgsql;

namespace Ticketing.Api.Migrations;

public sealed class MigrationRunner(IConfiguration configuration, ILogger<MigrationRunner> logger)
{
    private static readonly Regex VersionPrefix = new(@"^(V\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Postgres is required to apply migrations.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await EnsureMigrationsTableAsync(connection, cancellationToken);

        foreach (var migration in LoadEmbeddedMigrations())
        {
            if (await IsAppliedAsync(connection, migration.Version, cancellationToken))
            {
                logger.LogInformation("Migration {Version} already applied; skipping.", migration.Version);
                continue;
            }

            await using var tx = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await using (var cmd = new NpgsqlCommand(migration.Sql, connection, tx))
                {
                    await cmd.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var insert = new NpgsqlCommand(
                    """
                    INSERT INTO schema_migrations (version)
                    VALUES (@version)
                    ON CONFLICT (version) DO NOTHING;
                    """,
                    connection,
                    tx))
                {
                    insert.Parameters.AddWithValue("version", migration.Version);
                    await insert.ExecuteNonQueryAsync(cancellationToken);
                }

                await tx.CommitAsync(cancellationToken);
                logger.LogInformation("Applied migration {Version} ({Name}).", migration.Version, migration.Name);
            }
            catch
            {
                await tx.RollbackAsync(cancellationToken);
                throw;
            }
        }
    }

    public static IReadOnlyList<MigrationScript> LoadEmbeddedMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var prefix = $"{typeof(MigrationRunner).Namespace}.";
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var scripts = new List<MigrationScript>();
        foreach (var resource in resources)
        {
            var fileName = resource[prefix.Length..];
            var match = VersionPrefix.Match(fileName);
            if (!match.Success)
            {
                throw new InvalidOperationException($"Migration resource '{fileName}' must start with V###.");
            }

            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing embedded migration '{resource}'.");
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();
            scripts.Add(new MigrationScript(match.Groups[1].Value.ToUpperInvariant(), fileName, sql));
        }

        return scripts;
    }

    private static async Task EnsureMigrationsTableAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version text PRIMARY KEY,
                applied_at timestamptz NOT NULL DEFAULT now()
            );
            """,
            connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> IsAppliedAsync(NpgsqlConnection connection, string version, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT 1 FROM schema_migrations WHERE version = @version LIMIT 1;",
            connection);
        cmd.Parameters.AddWithValue("version", version);
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }
}

public sealed record MigrationScript(string Version, string Name, string Sql);
