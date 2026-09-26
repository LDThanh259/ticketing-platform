using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Inventory.Infrastructure.Persistence.Migrations;

public partial class AddInventoryBucketVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "Version",
            table: "inventory_buckets",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Version", table: "inventory_buckets");
    }
}
