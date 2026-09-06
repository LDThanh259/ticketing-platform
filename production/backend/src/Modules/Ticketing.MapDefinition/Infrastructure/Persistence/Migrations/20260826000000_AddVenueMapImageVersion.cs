using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.MapDefinition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Thêm cột Version (optimistic concurrency) vào map_venue_images — nền tảng
    /// chống ghi đè khi 2 người cùng sửa sơ đồ (PUT /api/map/venues/{id}).
    /// </summary>
    public partial class AddVenueMapImageVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Version",
                table: "map_venue_images",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                // Giá trị mặc định cho các dòng hiện có — mỗi lần save sẽ được
                // thay bằng Guid mới nên không cần giữ giá trị này lâu dài.
                defaultValue: "00000000-0000-0000-0000-000000000000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Version",
                table: "map_venue_images");
        }
    }
}
