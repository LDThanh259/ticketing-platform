using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMapVersionSourceEventId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceEventId",
                table: "map_versions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_map_versions_SourceEventId",
                table: "map_versions",
                column: "SourceEventId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_map_versions_SourceEventId",
                table: "map_versions");

            migrationBuilder.DropColumn(
                name: "SourceEventId",
                table: "map_versions");
        }
    }
}
