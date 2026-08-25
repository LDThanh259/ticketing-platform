using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVenueMapImageRotation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Rotation",
                table: "map_venue_images",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Rotation",
                table: "map_venue_images");
        }
    }
}
