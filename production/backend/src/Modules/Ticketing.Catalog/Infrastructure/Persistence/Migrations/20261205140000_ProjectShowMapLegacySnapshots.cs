using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

/// <summary>Repair compatibility pointers for maps written before legacy clients were retained.</summary>
[DbContext(typeof(CatalogDbContext))]
[Migration("20261205140000_ProjectShowMapLegacySnapshots")]
public sealed class ProjectShowMapLegacySnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF to_regclass('map_versions') IS NULL THEN
                    IF EXISTS (SELECT 1 FROM show_maps) THEN
                        RAISE EXCEPTION 'Show map compatibility preflight: migrate MapDefinition before Catalog.';
                    END IF;
                    RETURN;
                END IF;
                IF EXISTS (
                    SELECT 1 FROM show_maps m
                    JOIN shows s ON s."Id" = m."ShowId"
                    JOIN events e ON e."Id" = s."EventId"
                    WHERE m."SchemaVersion" <> 1 OR e."VenueId" IS NULL
                        OR (m."SnapshotJson" ->> 'venueId')::uuid IS DISTINCT FROM e."VenueId"
                ) THEN
                    RAISE EXCEPTION 'Show map compatibility preflight: a show map has invalid venue or schema metadata.';
                END IF;

                -- Serialize version-number allocation with other snapshot inserts. Deploy
                -- with writers stopped; immutable historical versions are never updated.
                LOCK TABLE map_versions IN SHARE ROW EXCLUSIVE MODE;
                WITH missing AS MATERIALIZED (
                    SELECT s."Id" AS show_id, e."Id" AS event_id, e."VenueId" AS venue_id,
                        m."SnapshotJson" AS snapshot, gen_random_uuid() AS version_id,
                        (COALESCE((SELECT MAX(v."VersionNumber") FROM map_versions v
                            WHERE v."CatalogVenueId" = e."VenueId"), 0)
                            + ROW_NUMBER() OVER (PARTITION BY e."VenueId" ORDER BY s."Id"))::integer AS number
                    FROM show_maps m
                    JOIN shows s ON s."Id" = m."ShowId"
                    JOIN events e ON e."Id" = s."EventId"
                    LEFT JOIN map_versions previous ON previous."Id" = s."MapVersionId"
                    WHERE previous."Id" IS NULL OR previous."SchemaVersion" <> 1
                        OR previous."CatalogVenueId" IS DISTINCT FROM e."VenueId"
                        OR (previous."SnapshotJson" - 'version' - 'updatedAt')
                            IS DISTINCT FROM (m."SnapshotJson" - 'version' - 'updatedAt')
                ), inserted AS (
                    INSERT INTO map_versions ("Id", "CatalogVenueId", "VersionNumber", "SchemaVersion",
                        "SnapshotJson", "CreatedAt", "SourceEventId")
                    SELECT version_id, venue_id, number, 1, snapshot, now(), event_id FROM missing
                    RETURNING "Id"
                )
                UPDATE shows s SET "MapVersionId" = missing.version_id
                FROM missing JOIN inserted ON inserted."Id" = missing.version_id
                WHERE s."Id" = missing.show_id;
            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Keep immutable snapshots and valid pointers for historical readers. This
        // data-only projection neither changes the model nor contracts the schema.
    }
}
