using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Ticketing.MapDefinition.Infrastructure.Persistence.Migrations;
using Xunit;

namespace Ticketing.MapDefinition.Tests;

public sealed class MigrationTests
{
    [Fact]
    public void AddVenueMapRevision_BackfillsEveryExistingMapSource()
    {
        var migration = new AddVenueMapRevision();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(AddVenueMapRevision).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
                 ?? throw new InvalidOperationException("AddVenueMapRevision.Up not found.");

        up.Invoke(migration, new object[] { builder });

        Assert.Contains(builder.Operations, operation =>
            operation is CreateTableOperation { Name: "map_venue_revisions" });
        var sql = string.Join("\n", builder.Operations
            .OfType<SqlOperation>()
            .Select(operation => operation.Sql));
        Assert.Contains("FROM map_sections", sql, StringComparison.Ordinal);
        Assert.Contains("FROM map_venue_images", sql, StringComparison.Ordinal);
        Assert.Contains("FROM map_versions", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT \"CatalogVenueId\", 0", sql, StringComparison.Ordinal);
        Assert.Contains("ON CONFLICT (\"CatalogVenueId\") DO NOTHING", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void DeduplicateVenueMapImages_KeepsNewestBeforeAddingUniqueIndex()
    {
        var migration = new DeduplicateVenueMapImages();
        var builder = new MigrationBuilder("Npgsql");
        var up = typeof(DeduplicateVenueMapImages).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)
                 ?? throw new InvalidOperationException("DeduplicateVenueMapImages.Up not found.");

        up.Invoke(migration, new object[] { builder });

        var sql = string.Join("\n", builder.Operations
            .OfType<SqlOperation>()
            .Select(operation => operation.Sql));
        Assert.Contains("DELETE FROM map_venue_images", sql, StringComparison.Ordinal);
        Assert.Contains("ROW_NUMBER()", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY \"CreatedAt\" DESC", sql, StringComparison.Ordinal);
        Assert.Contains(builder.Operations, operation =>
            operation is CreateIndexOperation { Name: "IX_map_venue_images_CatalogVenueId", IsUnique: true });
    }
}
