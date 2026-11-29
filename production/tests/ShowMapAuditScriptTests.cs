using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Identity.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

[Collection(TicketingPostgresCollection.Name)]
public sealed class ShowMapAuditScriptTests(TicketPostgresFixture fixture) : IClassFixture<TicketPostgresFixture>
{
    [PostgresFact]
    public async Task AuditScript_RunsReadOnly_AgainstAllExpandedModuleSchemas()
    {
        await using (var identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(fixture.ConnectionString).Options)) await identity.Database.MigrateAsync();
        await using (var maps = new MapDefinitionDbContext(new DbContextOptionsBuilder<MapDefinitionDbContext>()
            .UseNpgsql(fixture.ConnectionString).Options)) await maps.Database.MigrateAsync();
        await using (var catalog = new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql(fixture.ConnectionString).Options)) await catalog.Database.MigrateAsync();
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "scripts", "audit_show_map_split.sql")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var sql = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "scripts", "audit_show_map_split.sql"));
        Assert.Contains("REPEATABLE READ READ ONLY", sql);
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var sets = 0;
        do
        {
            sets++;
            while (await reader.ReadAsync())
            {
                // Empty synthetic DB: all reported aggregate/discrepancy counts must be zero,
                // and no row-level discrepancy query may return a record.
                Assert.True(reader.FieldCount is 1 or 2);
                Assert.Equal(typeof(long), reader.GetFieldType(reader.FieldCount - 1));
                Assert.Equal(0, reader.GetInt64(reader.FieldCount - 1));
            }
        } while (await reader.NextResultAsync());
        Assert.True(sets >= 9);
    }
}
