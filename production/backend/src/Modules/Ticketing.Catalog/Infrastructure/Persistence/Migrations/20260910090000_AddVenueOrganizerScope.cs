using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

public partial class AddVenueOrganizerScope : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "OrganizerId",
            table: "venues",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("UPDATE venues v SET \"OrganizerId\" = e.\"OrganizerId\" FROM events e WHERE e.\"VenueId\" = v.\"Id\" AND v.\"OrganizerId\" IS NULL;");
        migrationBuilder.CreateIndex("IX_venues_OrganizerId", "venues", "OrganizerId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_venues_OrganizerId", "venues");
        migrationBuilder.DropColumn("OrganizerId", "venues");
    }
}
