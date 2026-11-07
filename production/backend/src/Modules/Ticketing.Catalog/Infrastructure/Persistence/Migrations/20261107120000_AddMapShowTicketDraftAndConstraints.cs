using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMapShowTicketDraftAndConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Preflight duplicate check: ngăn chặn việc siết unique constraint nếu còn trùng lặp
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    duplicate_count integer;
                BEGIN
                    SELECT COUNT(*) INTO duplicate_count
                    FROM (
                        SELECT "ShowId", "SeatMapSectionId"
                        FROM "ticket_types"
                        WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed'
                        GROUP BY "ShowId", "SeatMapSectionId"
                        HAVING COUNT(*) > 1
                    ) duplicates;
                    IF duplicate_count > 0 THEN
                        RAISE EXCEPTION
                            'Cannot enforce unique active ticket section links: % duplicate (ShowId, SeatMapSectionId) group(s) remain. Reconcile them before retrying the migration.',
                            duplicate_count;
                    END IF;
                END
                $$;
                """);

            // 2. Thêm ConfigRevision trên shows
            migrationBuilder.AddColumn<int>(
                name: "ConfigRevision",
                table: "shows",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // 3. Thêm SalesMode và PlannedCapacity trên ticket_types
            migrationBuilder.AddColumn<int>(
                name: "PlannedCapacity",
                table: "ticket_types",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalesMode",
                table: "ticket_types",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Unconfigured");

            // 4. Backfill legacy ticket types: vé có SeatMapSectionId -> Mapped, vé không có -> GeneralAdmission
            migrationBuilder.Sql("""
                UPDATE "ticket_types"
                SET "SalesMode" = CASE
                    WHEN "SeatMapSectionId" IS NOT NULL THEN 'Mapped'
                    ELSE 'GeneralAdmission'
                END,
                "PlannedCapacity" = "Capacity"
                WHERE "SalesMode" = 'Unconfigured';
                """);

            // 5. Thay thế index cũ bằng Partial Unique Index (loại trừ vé Closed)
            migrationBuilder.DropIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types");

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                unique: true,
                filter: "\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'");

            // 6. Tạo bảng event_drafts
            migrationBuilder.CreateTable(
                name: "event_drafts",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    VenueId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    DraftJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_event_drafts", x => x.EventId);
                    table.ForeignKey(
                        name: "FK_event_drafts_events_EventId",
                        column: x => x.EventId,
                        principalTable: "events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "event_drafts");

            migrationBuilder.DropIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types");

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                filter: "\"SeatMapSectionId\" IS NOT NULL");

            migrationBuilder.DropColumn(
                name: "SalesMode",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "PlannedCapacity",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "ConfigRevision",
                table: "shows");
        }
    }
}
