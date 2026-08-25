using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBucketHolds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "inventory_bucket_holds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    HoldId = table.Column<Guid>(type: "uuid", nullable: false),
                    BucketId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Released = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_bucket_holds", x => x.Id);
                    table.CheckConstraint("chk_bucket_hold_quantity", "\"Quantity\" > 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_bucket_holds_BucketId",
                table: "inventory_bucket_holds",
                column: "BucketId",
                filter: "\"Released\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_bucket_holds_ExpiresAt",
                table: "inventory_bucket_holds",
                column: "ExpiresAt",
                filter: "\"Released\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_bucket_holds_HoldId_BucketId",
                table: "inventory_bucket_holds",
                columns: new[] { "HoldId", "BucketId" },
                unique: true,
                filter: "\"Released\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inventory_bucket_holds");
        }
    }
}
