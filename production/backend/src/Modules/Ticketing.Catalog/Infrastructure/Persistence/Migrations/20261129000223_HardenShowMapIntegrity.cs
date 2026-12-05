using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenShowMapIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX IF NOT EXISTS "AK_ticket_types_ShowId_Id_SeatMapSectionId"
                    ON "ticket_types" ("ShowId", "Id", "SeatMapSectionId");
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM "ticket_types" t
                        LEFT JOIN "show_map_sections" s ON (s."ShowId", s."SectionId") = (t."ShowId", t."SeatMapSectionId")
                        WHERE t."SeatMapSectionId" IS NOT NULL AND s."SectionId" IS NULL
                    ) THEN
                        RAISE EXCEPTION 'Show map preflight: a ticket type references a missing show/section. Backfill its assigned immutable snapshot first.';
                    END IF;
                    IF EXISTS (
                        SELECT 1 FROM "ticket_type_seat_allocations" a
                        LEFT JOIN "show_map_seats" s ON (s."ShowId", s."SeatId", s."SectionId") = (a."ShowId", a."SeatDefinitionId", a."SectionId")
                        WHERE s."SeatId" IS NULL OR NOT s."IsActive"
                    ) THEN
                        RAISE EXCEPTION 'Show map preflight: an allocation references a missing, inactive or wrong-section show seat.';
                    END IF;
                END $$;
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_ticket_type_seat_allocations_show_map_seats_ShowId_SeatDefi~",
                table: "ticket_type_seat_allocations",
                columns: new[] { "ShowId", "SeatDefinitionId", "SectionId" },
                principalTable: "show_map_seats",
                principalColumns: new[] { "ShowId", "SeatId", "SectionId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ticket_types_show_map_sections_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                principalTable: "show_map_sections",
                principalColumns: new[] { "ShowId", "SectionId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ticket_type_seat_allocations_show_map_seats_ShowId_SeatDefi~",
                table: "ticket_type_seat_allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_ticket_types_show_map_sections_ShowId_SeatMapSectionId",
                table: "ticket_types");

            // AddShowMaps owns this index and its raw, deferrable ticket-section FK.
            // Up only adopts it into the EF model; retain it until AddShowMaps.Down
            // removes the dependent FK and then the index in the correct order.
        }
    }
}
