using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVenueMapRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "map_venue_revisions",
                columns: table => new
                {
                    CatalogVenueId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_map_venue_revisions", x => x.CatalogVenueId);
                });

            // Existing live maps predate the revision row. Seed version 0 so the
            // first post-migration save cannot race a missing-row primary-key insert.
            migrationBuilder.Sql(
                "INSERT INTO map_venue_revisions (\"CatalogVenueId\", \"Version\", \"UpdatedAt\")\n" +
                "SELECT \"CatalogVenueId\", 0, CURRENT_TIMESTAMP FROM (\n" +
                "    SELECT \"CatalogVenueId\" FROM map_sections\n" +
                "    UNION\n" +
                "    SELECT \"CatalogVenueId\" FROM map_venue_images\n" +
                "    UNION\n" +
                "    SELECT \"CatalogVenueId\" FROM map_versions\n" +
                ") AS existing_maps\n" +
                "ON CONFLICT (\"CatalogVenueId\") DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "map_venue_revisions");
        }
    }
}
