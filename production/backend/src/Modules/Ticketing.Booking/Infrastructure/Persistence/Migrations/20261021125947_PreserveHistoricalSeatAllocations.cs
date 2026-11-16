using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PreserveHistoricalSeatAllocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_order_item_seat_allocations_InventoryUnitId",
                table: "order_item_seat_allocations");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_seat_allocations_InventoryUnitId",
                table: "order_item_seat_allocations",
                column: "InventoryUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_seat_allocations_OrderItemId_InventoryUnitId",
                table: "order_item_seat_allocations",
                columns: new[] { "OrderItemId", "InventoryUnitId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never delete historical snapshots to restore the old global uniqueness.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM order_item_seat_allocations
                               GROUP BY "InventoryUnitId" HAVING COUNT(*) > 1) THEN
                        RAISE EXCEPTION 'Historical seat allocations share inventory; roll back the application binary without downgrading this schema.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(
                name: "IX_order_item_seat_allocations_InventoryUnitId",
                table: "order_item_seat_allocations");

            migrationBuilder.DropIndex(
                name: "IX_order_item_seat_allocations_OrderItemId_InventoryUnitId",
                table: "order_item_seat_allocations");

            migrationBuilder.CreateIndex(
                name: "IX_order_item_seat_allocations_InventoryUnitId",
                table: "order_item_seat_allocations",
                column: "InventoryUnitId",
                unique: true);
        }
    }
}
