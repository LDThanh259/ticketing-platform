using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Inventory.Infrastructure.Persistence.Migrations;

[DbContext(typeof(InventoryDbContext))]
[Migration("20261010120000_HardenInventoryConstraints")]
public partial class HardenInventoryConstraints : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "SoldAt",
            table: "inventory_bucket_holds",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("""
            ALTER TABLE "inventory_buckets"
            ADD CONSTRAINT "chk_bucket_nonnegative"
            CHECK ("HeldQuantity" >= 0 AND "SoldQuantity" >= 0 AND "SellableCapacity" >= 0)
            NOT VALID;
            """);

        migrationBuilder.Sql("""
            ALTER TABLE "inventory_units"
            ADD CONSTRAINT "chk_inventory_unit_hold_state"
            CHECK (
                ("Status" = 'Held' AND "ActiveHoldId" IS NOT NULL AND "HoldExpiresAt" IS NOT NULL)
                OR ("Status" <> 'Held' AND "ActiveHoldId" IS NULL)
            ) NOT VALID;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE \"inventory_units\" DROP CONSTRAINT \"chk_inventory_unit_hold_state\";");
        migrationBuilder.Sql("ALTER TABLE \"inventory_buckets\" DROP CONSTRAINT \"chk_bucket_nonnegative\";");
        migrationBuilder.DropColumn(name: "SoldAt", table: "inventory_bucket_holds");
    }
}
