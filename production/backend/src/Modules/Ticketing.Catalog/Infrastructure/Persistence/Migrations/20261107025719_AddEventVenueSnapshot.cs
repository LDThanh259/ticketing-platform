using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEventVenueSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VenueAddressDetail",
                table: "events",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueDistrict",
                table: "events",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueName",
                table: "events",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueProvince",
                table: "events",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueWard",
                table: "events",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE events AS e
                SET "VenueName" = v."Name",
                    "VenueProvince" = v."Province",
                    "VenueDistrict" = v."District",
                    "VenueWard" = v."Ward",
                    "VenueAddressDetail" = v."AddressDetail"
                FROM venues AS v
                WHERE e."VenueId" = v."Id" AND e."VenueName" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VenueAddressDetail",
                table: "events");

            migrationBuilder.DropColumn(
                name: "VenueDistrict",
                table: "events");

            migrationBuilder.DropColumn(
                name: "VenueName",
                table: "events");

            migrationBuilder.DropColumn(
                name: "VenueProvince",
                table: "events");

            migrationBuilder.DropColumn(
                name: "VenueWard",
                table: "events");
        }
    }
}
