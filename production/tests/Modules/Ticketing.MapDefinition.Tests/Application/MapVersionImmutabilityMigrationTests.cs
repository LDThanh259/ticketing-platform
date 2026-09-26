using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Ticketing.MapDefinition.Infrastructure.Persistence.Migrations;
using Xunit;

namespace Ticketing.MapDefinition.Tests.Application;

public sealed class MapVersionImmutabilityMigrationTests
{
    [Fact]
    public void Migration_RejectsUpdateAndDeleteAtDatabaseBoundary()
    {
        var migration = new ProtectMapVersionImmutability();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(ProtectMapVersionImmutability).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("ProtectMapVersionImmutability.Up not found.");

        up.Invoke(migration, [builder]);

        var sql = string.Join("\n", builder.Operations.OfType<SqlOperation>().Select(operation => operation.Sql));
        Assert.Contains("BEFORE UPDATE OR DELETE", sql, StringComparison.Ordinal);
        Assert.Contains("map_versions rows are immutable", sql, StringComparison.Ordinal);
        Assert.Equal("20260925150000_ProtectMapVersionImmutability",
            migration.GetType().GetCustomAttribute<MigrationAttribute>()?.Id);
    }
}
