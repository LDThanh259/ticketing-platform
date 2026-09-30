using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketSeatSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InventoryUnitId",
                table: "tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MapVersionId",
                table: "tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeatLabel",
                table: "tickets",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SectionId",
                table: "tickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets",
                columns: new[] { "ShowId", "InventoryUnitId" },
                unique: true,
                filter: "\"InventoryUnitId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_tickets_ShowId_InventoryUnitId",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "InventoryUnitId",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "MapVersionId",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "SeatLabel",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "SectionId",
                table: "tickets");
        }
    }
}
