using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.MapDefinition.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations;

/// <summary>
/// Database guard for immutable show snapshots. Application code is not the
/// only writer in a deployment, so PostgreSQL rejects UPDATE/DELETE directly.
/// </summary>
[DbContext(typeof(MapDefinitionDbContext))]
[Migration("20260925150000_ProtectMapVersionImmutability")]
public partial class ProtectMapVersionImmutability : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION reject_map_versions_mutation()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                RAISE EXCEPTION 'map_versions rows are immutable' USING ERRCODE = '55000';
            END;
            $$;

            CREATE TRIGGER map_versions_immutable
            BEFORE UPDATE OR DELETE ON "map_versions"
            FOR EACH ROW EXECUTE FUNCTION reject_map_versions_mutation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS map_versions_immutable ON \"map_versions\";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS reject_map_versions_mutation();");
    }
}
