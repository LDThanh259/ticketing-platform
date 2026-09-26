using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeduplicateVenueMapImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM map_venue_images
                WHERE "Id" IN
                (
                    SELECT "Id"
                    FROM
                    (
                        SELECT "Id",
                               ROW_NUMBER() OVER
                               (
                                   PARTITION BY "CatalogVenueId"
                                   ORDER BY "CreatedAt" DESC, "Id" DESC
                               ) AS "row_number"
                        FROM map_venue_images
                    ) ranked
                    WHERE "row_number" > 1
                );
                """);
            migrationBuilder.DropIndex(
                name: "IX_map_venue_images_CatalogVenueId",
                table: "map_venue_images");

            migrationBuilder.CreateIndex(
                name: "IX_map_venue_images_CatalogVenueId",
                table: "map_venue_images",
                column: "CatalogVenueId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_map_venue_images_CatalogVenueId",
                table: "map_venue_images");

            migrationBuilder.CreateIndex(
                name: "IX_map_venue_images_CatalogVenueId",
                table: "map_venue_images",
                column: "CatalogVenueId");
        }
    }
}
