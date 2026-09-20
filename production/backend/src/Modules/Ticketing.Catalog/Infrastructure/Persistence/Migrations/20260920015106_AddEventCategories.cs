using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEventCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "event_categories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_event_categories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "event_category_assignments",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_event_category_assignments", x => new { x.EventId, x.CategoryId });
                    table.ForeignKey(
                        name: "FK_event_category_assignments_event_categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "event_categories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_event_category_assignments_events_EventId",
                        column: x => x.EventId,
                        principalTable: "events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_event_categories_IsActive_SortOrder",
                table: "event_categories",
                columns: new[] { "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_event_categories_Slug",
                table: "event_categories",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_event_category_assignments_CategoryId",
                table: "event_category_assignments",
                column: "CategoryId");

            migrationBuilder.Sql("""
                INSERT INTO event_categories ("Id", "Slug", "Name", "IsActive", "SortOrder", "CreatedAt", "UpdatedAt")
                VALUES
                    ('10000000-0000-0000-0000-000000000001', 'live-music', 'Nhạc sống', true, 0, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000002', 'stage-art', 'Sân khấu & Nghệ thuật', true, 1, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000003', 'sport', 'Thể thao', true, 2, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000004', 'festival-market', 'Lễ hội & Hội chợ', true, 3, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000005', 'exhibition', 'Triển lãm', true, 4, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000006', 'food', 'Ẩm thực', true, 5, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000007', 'family-kids', 'Gia đình & Thiếu nhi', true, 6, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000008', 'workshop', 'Hội thảo & Workshop', true, 7, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP),
                    ('10000000-0000-0000-0000-000000000009', 'travel-experience', 'Tham quan & Trải nghiệm', true, 8, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP);

                INSERT INTO event_category_assignments ("EventId", "CategoryId")
                SELECT e."Id", c."Id"
                FROM events e
                JOIN event_categories c ON c."Slug" = CASE lower(trim(e."Category"))
                    WHEN 'music' THEN 'live-music'
                    WHEN 'nhạc sống' THEN 'live-music'
                    WHEN 'sport' THEN 'sport'
                    WHEN 'thể thao' THEN 'sport'
                    WHEN 'art' THEN 'stage-art'
                    WHEN 'sân khấu & nghệ thuật' THEN 'stage-art'
                    WHEN 'workshop' THEN 'workshop'
                    WHEN 'hội thảo' THEN 'workshop'
                    WHEN 'hội thảo & workshop' THEN 'workshop'
                    ELSE NULL
                END
                WHERE e."Category" IS NOT NULL
                ON CONFLICT ("EventId", "CategoryId") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "event_category_assignments");

            migrationBuilder.DropTable(
                name: "event_categories");
        }
    }
}
