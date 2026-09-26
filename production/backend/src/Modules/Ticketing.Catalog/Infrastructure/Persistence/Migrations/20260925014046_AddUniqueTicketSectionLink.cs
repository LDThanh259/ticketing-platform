using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueTicketSectionLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never silently relink or delete legacy tickets: block the migration
            // with an actionable count until an operator reconciles duplicate links.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    duplicate_count integer;
                BEGIN
                    SELECT COUNT(*) INTO duplicate_count
                    FROM (
                        SELECT "ShowId", "SeatMapSectionId"
                        FROM "ticket_types"
                        WHERE "SeatMapSectionId" IS NOT NULL
                        GROUP BY "ShowId", "SeatMapSectionId"
                        HAVING COUNT(*) > 1
                    ) duplicates;
                    IF duplicate_count > 0 THEN
                        RAISE EXCEPTION
                            'Cannot enforce unique ticket section links: % duplicate (ShowId, SeatMapSectionId) group(s) remain. Reconcile them before retrying the migration.',
                            duplicate_count;
                    END IF;
                END
                $$;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                unique: true,
                filter: "\"SeatMapSectionId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types");
        }
    }
}
