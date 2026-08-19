using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20260816070000_AddCutoverState")]
    public partial class AddCutoverState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cutover_state",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cutover_state", x => x.key);
                });

            // Backfill (Phase 11): user cũ chưa có status → active; user thiếu
            // external_subject nhưng có email → lấy email làm subject.
            migrationBuilder.Sql(
                "UPDATE users SET status = 'active' WHERE status IS NULL OR status = '';");
            migrationBuilder.Sql(
                "UPDATE users SET external_subject = email WHERE (external_subject IS NULL OR external_subject = '') AND email IS NOT NULL AND email <> '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "cutover_state");
        }
    }
}