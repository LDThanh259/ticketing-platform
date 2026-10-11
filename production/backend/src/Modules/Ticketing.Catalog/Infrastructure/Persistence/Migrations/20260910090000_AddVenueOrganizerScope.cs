using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Catalog.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CatalogDbContext))]
[Migration("20260910090000_AddVenueOrganizerScope")]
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
