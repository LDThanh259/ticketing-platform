using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderItemSeatAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SelectionOrdinal",
                table: "hold_items",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "order_item_seat_allocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketOrdinal = table.Column<int>(type: "integer", nullable: false),
                    InventoryUnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatLabel = table.Column<string>(type: "text", nullable: false),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    MapVersionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_item_seat_allocations", x => x.Id);
                    table.CheckConstraint("chk_seat_allocation_ordinal", "\"TicketOrdinal\" > 0");
                    table.ForeignKey(
                        name: "FK_order_item_seat_allocations_order_items_OrderItemId",
                        column: x => x.OrderItemId,
                        principalTable: "order_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_hold_items_HoldId_SelectionOrdinal",
                table: "hold_items",
                columns: new[] { "HoldId", "SelectionOrdinal" },
                unique: true,
                filter: "\"SelectionOrdinal\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_seat_allocations_InventoryUnitId",
                table: "order_item_seat_allocations",
                column: "InventoryUnitId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_order_item_seat_allocations_OrderItemId_TicketOrdinal",
                table: "order_item_seat_allocations",
                columns: new[] { "OrderItemId", "TicketOrdinal" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_item_seat_allocations");

            migrationBuilder.DropIndex(
                name: "IX_hold_items_HoldId_SelectionOrdinal",
                table: "hold_items");

            migrationBuilder.DropColumn(
                name: "SelectionOrdinal",
                table: "hold_items");
        }
    }
}
