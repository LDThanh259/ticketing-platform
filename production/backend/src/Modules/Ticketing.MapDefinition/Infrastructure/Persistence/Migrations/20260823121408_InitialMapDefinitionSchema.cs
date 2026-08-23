using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialMapDefinitionSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "map_sections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CatalogVenueId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PolygonPointsJson = table.Column<string>(type: "jsonb", nullable: true),
                    Color = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    GaCapacity = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_map_sections", x => x.Id);
                    table.CheckConstraint("chk_section_type_capacity", "(\"Type\" = 'Ga' AND \"GaCapacity\" IS NOT NULL) OR (\"Type\" = 'Seated' AND \"GaCapacity\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "map_venue_images",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CatalogVenueId = table.Column<Guid>(type: "uuid", nullable: false),
                    MapImageUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_map_venue_images", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "map_rows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RowLabel = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_map_rows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_map_rows_map_sections_SectionId",
                        column: x => x.SectionId,
                        principalTable: "map_sections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "map_seat_definitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    PositionX = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    PositionY = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_map_seat_definitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_map_seat_definitions_map_rows_RowId",
                        column: x => x.RowId,
                        principalTable: "map_rows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_map_rows_SectionId_RowLabel",
                table: "map_rows",
                columns: new[] { "SectionId", "RowLabel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_map_seat_definitions_IsActive",
                table: "map_seat_definitions",
                column: "IsActive",
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_map_seat_definitions_RowId_SeatNumber",
                table: "map_seat_definitions",
                columns: new[] { "RowId", "SeatNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_map_sections_CatalogVenueId",
                table: "map_sections",
                column: "CatalogVenueId");

            migrationBuilder.CreateIndex(
                name: "IX_map_venue_images_CatalogVenueId",
                table: "map_venue_images",
                column: "CatalogVenueId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "map_seat_definitions");

            migrationBuilder.DropTable(
                name: "map_venue_images");

            migrationBuilder.DropTable(
                name: "map_rows");

            migrationBuilder.DropTable(
                name: "map_sections");
        }
    }
}
