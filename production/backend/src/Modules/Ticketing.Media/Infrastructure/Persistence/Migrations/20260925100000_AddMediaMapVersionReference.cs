using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Media.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Media.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Stores the exact immutable map version that published a public image.
    /// </summary>
    [DbContext(typeof(MediaDbContext))]
    [Migration("20260925100000_AddMediaMapVersionReference")]
    public partial class AddMediaMapVersionReference : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PublicMapVersionId",
                table: "media_assets",
                type: "uuid",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PublicMapVersionId",
                table: "media_assets");
        }
    }
}
