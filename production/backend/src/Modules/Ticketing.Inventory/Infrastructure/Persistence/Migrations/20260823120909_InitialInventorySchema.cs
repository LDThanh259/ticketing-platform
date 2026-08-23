using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialInventorySchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "inventory_buckets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SellableCapacity = table.Column<int>(type: "integer", nullable: false),
                    SoldQuantity = table.Column<int>(type: "integer", nullable: false),
                    HeldQuantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_buckets", x => x.Id);
                    table.CheckConstraint("chk_bucket_capacity", "\"HeldQuantity\" + \"SoldQuantity\" <= \"SellableCapacity\"");
                });

            migrationBuilder.CreateTable(
                name: "inventory_units",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RowLabel = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SeatNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ActiveHoldId = table.Column<Guid>(type: "uuid", nullable: true),
                    HoldExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SoldAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_units", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_buckets_TicketTypeId",
                table: "inventory_buckets",
                column: "TicketTypeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_units_HoldExpiresAt",
                table: "inventory_units",
                column: "HoldExpiresAt",
                filter: "\"Status\" = 'Held'");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_units_ShowId_SeatDefinitionId",
                table: "inventory_units",
                columns: new[] { "ShowId", "SeatDefinitionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_inventory_units_ShowId_Status",
                table: "inventory_units",
                columns: new[] { "ShowId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_buckets");

            migrationBuilder.DropTable(
                name: "inventory_units");
        }
    }
}
