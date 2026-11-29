using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowRevokedSeatResale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets");

            migrationBuilder.CreateIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets",
                columns: new[] { "ShowId", "InventoryUnitId" },
                unique: true,
                filter: "\"InventoryUnitId\" IS NOT NULL AND \"Status\" <> 'Revoked'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets");

            migrationBuilder.CreateIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets",
                columns: new[] { "ShowId", "InventoryUnitId" },
                unique: true,
                filter: "\"InventoryUnitId\" IS NOT NULL");
        }
    }
}
