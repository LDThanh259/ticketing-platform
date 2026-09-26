using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Catalog.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// Rollout gate for legacy published rows. A deployment must explicitly
/// backfill each active offline show with an immutable map snapshot first;
/// silently fabricating snapshot IDs would make public map/image links drift.
/// </summary>
[DbContext(typeof(CatalogDbContext))]
[Migration("20260925153000_GatePublishedMapBackfill")]
public partial class GatePublishedMapBackfill : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM "shows" s
                    JOIN "events" e ON e."Id" = s."EventId"
                    WHERE e."Mode" = 'Offline'
                      AND e."Status" IN ('Published', 'Completed')
                      AND s."Status" NOT IN ('Cancelled', 'Completed')
                      AND s."MapVersionId" IS NULL
                ) THEN
                    RAISE EXCEPTION 'Catalog rollout blocked: backfill immutable map versions for active published offline shows before migrating';
                END IF;
            END $$;
            """);
    }
}
