using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Ticketing.Catalog.Infrastructure.Persistence.Migrations;
using Xunit;

namespace Ticketing.Catalog.Tests.Infrastructure;

public sealed class TicketSectionLinkMigrationTests
{
    [Fact]
    public void AddUniqueTicketSectionLink_PreflightsDuplicatesBeforeCreatingPartialUniqueIndex()
    {
        var migration = new AddUniqueTicketSectionLink();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(AddUniqueTicketSectionLink).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("AddUniqueTicketSectionLink.Up not found.");

        up.Invoke(migration, new object[] { builder });

        var operations = builder.Operations;
        var sqlIndex = operations.ToList().FindIndex(operation => operation is SqlOperation);
        var createIndex = operations.OfType<CreateIndexOperation>().Single();
        Assert.True(sqlIndex >= 0);
        Assert.True(sqlIndex < operations.ToList().IndexOf(createIndex));

        var sql = string.Join("\n", operations.OfType<SqlOperation>().Select(operation => operation.Sql));
        Assert.Contains("duplicate_count", sql, StringComparison.Ordinal);
        Assert.Contains("GROUP BY \"ShowId\", \"SeatMapSectionId\"", sql, StringComparison.Ordinal);
        Assert.True(createIndex.IsUnique);
        Assert.Equal(new[] { "ShowId", "SeatMapSectionId" }, createIndex.Columns);
        Assert.Equal("\"SeatMapSectionId\" IS NOT NULL", createIndex.Filter);
    }
}

public sealed class CatalogPostgresFactAttribute : FactAttribute
{
    public CatalogPostgresFactAttribute()
    {
        if (!TicketSectionLinkPostgres.CanConnect())
        {
            if (string.Equals(Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase)
                || Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES") == "1")
                throw new InvalidOperationException("PostgreSQL is required for catalog integration tests, but the configured connection is unavailable.");
            Skip = "PostgreSQL is unavailable; this is not production evidence.";
        }
    }
}

public sealed class TicketSectionLinkPostgres
{
    // Test discovery creates one attribute per case; share the connection probe.
    private static readonly Lazy<bool> Probe = new(ProbeConnection);

    public static string ResolveConnectionString() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? Environment.GetEnvironmentVariable("TICKETING_TEST_DB")
        ?? "Host=localhost;Port=5433;Database=ticketing_payment_test;Username=postgres;Password=postgres";

    public static bool CanConnect() => Probe.Value;

    private static bool ProbeConnection()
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
}

public sealed class TicketSectionLinkConcurrencyTests
{
    [CatalogPostgresFact]
    public async Task UniqueIndex_RejectsOneOfTwoConcurrentRelinkWrites()
    {
        var baseConnectionString = TicketSectionLinkPostgres.ResolveConnectionString();
        var schema = $"catalog_link_{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            SearchPath = schema,
        };

        await using var admin = new NpgsqlConnection(baseConnectionString);
        await admin.OpenAsync();
        try
        {
            await using (var createSchema = admin.CreateCommand())
            {
                createSchema.CommandText = $"CREATE SCHEMA \"{schema}\"";
                await createSchema.ExecuteNonQueryAsync();
            }

            await using var setup = new NpgsqlConnection(builder.ConnectionString);
            await setup.OpenAsync();
            await using (var createTable = setup.CreateCommand())
            {
                createTable.CommandText = """
                    CREATE TABLE "ticket_types" (
                        "Id" uuid NOT NULL PRIMARY KEY,
                        "ShowId" uuid NOT NULL,
                        "SeatMapSectionId" uuid NULL
                    );
                    CREATE UNIQUE INDEX "IX_ticket_types_ShowId_SeatMapSectionId"
                        ON "ticket_types" ("ShowId", "SeatMapSectionId")
                        WHERE "SeatMapSectionId" IS NOT NULL;
                    """;
                await createTable.ExecuteNonQueryAsync();
            }

            var showId = Guid.NewGuid();
            var firstTicketTypeId = Guid.NewGuid();
            var secondTicketTypeId = Guid.NewGuid();
            var sectionId = Guid.NewGuid();
            await using (var seed = setup.CreateCommand())
            {
                seed.CommandText = """
                    INSERT INTO "ticket_types" ("Id", "ShowId", "SeatMapSectionId")
                    VALUES (@firstId, @showId, NULL), (@secondId, @showId, NULL);
                    """;
                seed.Parameters.AddWithValue("firstId", firstTicketTypeId);
                seed.Parameters.AddWithValue("secondId", secondTicketTypeId);
                seed.Parameters.AddWithValue("showId", showId);
                await seed.ExecuteNonQueryAsync();
            }

            var results = await Task.WhenAll(
                TryRelinkAsync(builder.ConnectionString, firstTicketTypeId, sectionId),
                TryRelinkAsync(builder.ConnectionString, secondTicketTypeId, sectionId));

            Assert.Single(results, result => result);
            Assert.Single(results, result => !result);
        }
        finally
        {
            await using var dropSchema = admin.CreateCommand();
            dropSchema.CommandText = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    private static async Task<bool> TryRelinkAsync(
        string connectionString,
        Guid ticketTypeId,
        Guid sectionId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE "ticket_types"
                SET "SeatMapSectionId" = @sectionId
                WHERE "Id" = @id;
                """;
            command.Parameters.AddWithValue("id", ticketTypeId);
            command.Parameters.AddWithValue("sectionId", sectionId);
            await command.ExecuteNonQueryAsync();
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            Assert.Equal("IX_ticket_types_ShowId_SeatMapSectionId", ex.ConstraintName);
            return false;
        }
    }
}
