using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShowSeatAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types");

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                filter: "\"SeatMapSectionId\" IS NOT NULL");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ticket_types_Id_ShowId",
                table: "ticket_types",
                columns: new[] { "Id", "ShowId" });

            migrationBuilder.CreateTable(
                name: "ticket_type_seat_allocations",
                columns: table => new
                {
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketTypeId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ticket_type_seat_allocations", x => new { x.ShowId, x.SeatDefinitionId });
                    table.ForeignKey(
                        name: "FK_ticket_type_seat_allocations_ticket_types_TicketTypeId_Show~",
                        columns: x => new { x.TicketTypeId, x.ShowId },
                        principalTable: "ticket_types",
                        principalColumns: new[] { "Id", "ShowId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ticket_type_seat_allocations_TicketTypeId",
                table: "ticket_type_seat_allocations",
                column: "TicketTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ticket_type_seat_allocations_TicketTypeId_ShowId",
                table: "ticket_type_seat_allocations",
                columns: new[] { "TicketTypeId", "ShowId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ticket_type_seat_allocations");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ticket_types_Id_ShowId",
                table: "ticket_types");

            migrationBuilder.DropIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types");

            migrationBuilder.CreateIndex(
                name: "IX_ticket_types_ShowId_SeatMapSectionId",
                table: "ticket_types",
                columns: new[] { "ShowId", "SeatMapSectionId" },
                unique: true,
                filter: "\"SeatMapSectionId\" IS NOT NULL");
        }
    }
}
