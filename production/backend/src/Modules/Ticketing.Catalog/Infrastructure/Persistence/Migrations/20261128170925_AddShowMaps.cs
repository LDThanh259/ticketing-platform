using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShowMaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SectionId",
                table: "ticket_type_seat_allocations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateTable(
                name: "show_maps",
                columns: table => new
                {
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceVenueMapRevision = table.Column<int>(type: "integer", nullable: true),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_show_maps", x => x.ShowId);
                    table.ForeignKey(
                        name: "FK_show_maps_shows_ShowId",
                        column: x => x.ShowId,
                        principalTable: "shows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "show_map_images",
                columns: table => new
                {
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImageId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImageUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Rotation = table.Column<int>(type: "integer", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_show_map_images", x => new { x.ShowId, x.ImageId });
                    table.ForeignKey(
                        name: "FK_show_map_images_show_maps_ShowId",
                        column: x => x.ShowId,
                        principalTable: "show_maps",
                        principalColumn: "ShowId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "show_map_sections",
                columns: table => new
                {
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    GaCapacity = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_show_map_sections", x => new { x.ShowId, x.SectionId });
                    table.CheckConstraint("chk_show_map_section_type", "(\"Type\" = 'Ga' AND \"GaCapacity\" IS NOT NULL AND \"GaCapacity\" >= 0 AND \"GaCapacity\" <= 100000) OR (\"Type\" = 'Seated' AND \"GaCapacity\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_show_map_sections_show_maps_ShowId",
                        column: x => x.ShowId,
                        principalTable: "show_maps",
                        principalColumn: "ShowId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "show_map_seats",
                columns: table => new
                {
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatId = table.Column<Guid>(type: "uuid", nullable: false),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RowLabel = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SeatNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_show_map_seats", x => new { x.ShowId, x.SeatId });
                    table.UniqueConstraint("AK_show_map_seats_ShowId_SeatId_SectionId", x => new { x.ShowId, x.SeatId, x.SectionId });
                    table.ForeignKey(
                        name: "FK_show_map_seats_show_map_sections_ShowId_SectionId",
                        columns: x => new { x.ShowId, x.SectionId },
                        principalTable: "show_map_sections",
                        principalColumns: new[] { "ShowId", "SectionId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_show_map_seats_show_maps_ShowId",
                        column: x => x.ShowId,
                        principalTable: "show_maps",
                        principalColumn: "ShowId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ticket_type_seat_allocations_ShowId_SeatDefinitionId_Sectio~",
                table: "ticket_type_seat_allocations",
                columns: new[] { "ShowId", "SeatDefinitionId", "SectionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_show_map_seats_ShowId_SeatId_SectionId",
                table: "show_map_seats",
                columns: new[] { "ShowId", "SeatId", "SectionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_show_map_seats_ShowId_SectionId_RowLabel_SeatNumber",
                table: "show_map_seats",
                columns: new[] { "ShowId", "SectionId", "RowLabel", "SeatNumber" },
                unique: true);

            // Backfill show maps from the immutable map version that each show used.
            // The venue map is not consulted: historical shows must keep their snapshot.
            migrationBuilder.Sql("""
                DO $backfill$
                BEGIN
                    IF to_regclass('map_versions') IS NULL THEN
                        IF EXISTS (SELECT 1 FROM "shows" WHERE "MapVersionId" IS NOT NULL) THEN
                            RAISE EXCEPTION 'Show map preflight: map_versions is unavailable but shows still reference it.';
                        END IF;
                    ELSE
                        IF EXISTS (
                            SELECT 1 FROM "shows" s LEFT JOIN "map_versions" mv ON mv."Id" = s."MapVersionId"
                            WHERE s."MapVersionId" IS NOT NULL AND (mv."Id" IS NULL OR mv."SchemaVersion" <> 1
                                OR jsonb_typeof(mv."SnapshotJson" -> 'sections') IS DISTINCT FROM 'array')
                        ) THEN
                            RAISE EXCEPTION 'Show map preflight: missing or unsupported assigned snapshot; refusing to reconstruct from a live venue.';
                        END IF;
                        EXECUTE $sql$
                        INSERT INTO "show_maps" ("ShowId","SourceVenueMapRevision","SchemaVersion","SnapshotJson","Revision","CreatedAt","UpdatedAt")
                        SELECT s."Id", NULL, mv."SchemaVersion", mv."SnapshotJson", 1, now(), now()
                        FROM "shows" s
                        JOIN "map_versions" mv ON mv."Id" = s."MapVersionId"
                        WHERE s."MapVersionId" IS NOT NULL
                        ON CONFLICT ("ShowId") DO NOTHING;

                        INSERT INTO "show_map_images" ("ShowId","ImageId","ImageUrl","Rotation","DisplayOrder")
                        SELECT sm."ShowId", gen_random_uuid(),
                               sm."SnapshotJson" ->> 'mapImageUrl',
                               COALESCE((sm."SnapshotJson" ->> 'mapImageRotation')::int, 0),
                               0
                        FROM "show_maps" sm
                        WHERE sm."SnapshotJson" ->> 'mapImageUrl' IS NOT NULL
                          AND length(sm."SnapshotJson" ->> 'mapImageUrl') > 0;

                        INSERT INTO "show_map_sections" ("ShowId","SectionId","Name","Type","GaCapacity")
                        SELECT sm."ShowId",
                               (section ->> 'id')::uuid,
                               section ->> 'name',
                               CASE WHEN (section ->> 'type')::int = 0 THEN 'Ga' ELSE 'Seated' END,
                               CASE WHEN (section ->> 'type')::int = 0 THEN (section ->> 'gaCapacity')::int END
                        FROM "show_maps" sm
                        CROSS JOIN LATERAL jsonb_array_elements(sm."SnapshotJson" -> 'sections') AS section;

                        INSERT INTO "show_map_seats" ("ShowId","SeatId","SectionId","RowLabel","SeatNumber","IsActive")
                        SELECT sm."ShowId",
                               (seat ->> 'id')::uuid,
                               (section ->> 'id')::uuid,
                               r ->> 'rowLabel',
                               seat ->> 'seatNumber',
                               COALESCE((seat ->> 'isActive')::boolean, true)
                        FROM "show_maps" sm
                        CROSS JOIN LATERAL jsonb_array_elements(sm."SnapshotJson" -> 'sections') AS section
                        CROSS JOIN LATERAL jsonb_array_elements(section -> 'rows') AS r
                        CROSS JOIN LATERAL jsonb_array_elements(r -> 'seats') AS seat
                        WHERE (section ->> 'type')::int = 1;
                        $sql$;
                    END IF;
                END $backfill$;

                UPDATE "ticket_type_seat_allocations" a
                SET "SectionId" = tt."SeatMapSectionId"
                FROM "ticket_types" tt
                WHERE tt."Id" = a."TicketTypeId" AND tt."ShowId" = a."ShowId";

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "ticket_type_seat_allocations" WHERE "SectionId" = '00000000-0000-0000-0000-000000000000') THEN
                        RAISE EXCEPTION 'Cannot backfill ticket seat allocations without a ticket type section.';
                    END IF;
                END $$;

                CREATE UNIQUE INDEX "AK_ticket_types_ShowId_Id_SeatMapSectionId"
                    ON "ticket_types" ("ShowId","Id","SeatMapSectionId");

                ALTER TABLE "ticket_type_seat_allocations"
                    ADD CONSTRAINT "FK_ticket_type_seat_allocations_ticket_types_ShowId_TicketTypeId_SectionId"
                    FOREIGN KEY ("ShowId","TicketTypeId","SectionId")
                    REFERENCES "ticket_types" ("ShowId","Id","SeatMapSectionId")
                    ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED;

                DO $$
                DECLARE maps_count bigint; images_count bigint; sections_count bigint; seats_count bigint;
                BEGIN
                    SELECT count(*) INTO maps_count FROM "show_maps";
                    SELECT count(*) INTO images_count FROM "show_map_images";
                    SELECT count(*) INTO sections_count FROM "show_map_sections";
                    SELECT count(*) INTO seats_count FROM "show_map_seats";
                    RAISE NOTICE 'show map backfill: maps=%, images=%, sections=%, seats=%. SourceVenueMapRevision remains NULL when no proven template revision exists.', maps_count, images_count, sections_count, seats_count;
                END $$;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "ticket_type_seat_allocations"
                    DROP CONSTRAINT IF EXISTS "FK_ticket_type_seat_allocations_ticket_types_ShowId_TicketTypeId_SectionId";
                DROP INDEX IF EXISTS "AK_ticket_types_ShowId_Id_SeatMapSectionId";
                """);
            migrationBuilder.DropTable(
                name: "show_map_images");

            migrationBuilder.DropTable(
                name: "show_map_seats");

            migrationBuilder.DropTable(
                name: "show_map_sections");

            migrationBuilder.DropTable(
                name: "show_maps");

            migrationBuilder.DropIndex(
                name: "IX_ticket_type_seat_allocations_ShowId_SeatDefinitionId_Sectio~",
                table: "ticket_type_seat_allocations");

            migrationBuilder.DropColumn(
                name: "SectionId",
                table: "ticket_type_seat_allocations");
        }
    }
}
