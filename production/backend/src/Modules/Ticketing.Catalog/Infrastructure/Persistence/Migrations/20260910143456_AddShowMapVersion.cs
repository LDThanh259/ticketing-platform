using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShowMapVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MapVersionId",
                table: "shows",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_shows_MapVersionId",
                table: "shows",
                column: "MapVersionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_shows_MapVersionId",
                table: "shows");

            migrationBuilder.DropColumn(
                name: "MapVersionId",
                table: "shows");
        }
    }
}
