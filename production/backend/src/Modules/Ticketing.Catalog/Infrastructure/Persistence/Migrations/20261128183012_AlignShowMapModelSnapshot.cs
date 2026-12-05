using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignShowMapModelSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "chk_ticket_type_sales_mode",
                table: "ticket_types",
                sql: "(\"SalesMode\" = 'Mapped' AND \"SeatMapSectionId\" IS NOT NULL) OR (\"SalesMode\" <> 'Mapped' AND \"SeatMapSectionId\" IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_ticket_type_sales_mode",
                table: "ticket_types");
        }
    }
}
