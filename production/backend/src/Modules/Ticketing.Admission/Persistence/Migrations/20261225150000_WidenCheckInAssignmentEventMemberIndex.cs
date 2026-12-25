using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <summary>
    /// Tin thu hồi quyền soát vé giữ mốc sớm nhất cả trên ca đã đóng, nên phải tìm theo
    /// EventMemberId mọi ca, không chỉ ca còn mở: index một phần theo RevokedAt IS NULL không phục vụ
    /// được truy vấn đó. Index mới bao cả hai (điều kiện RevokedAt lọc trên các dòng của một bản ghi).
    /// </summary>
    public partial class WidenCheckInAssignmentEventMemberIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_check_in_assignments_active_event_member",
                table: "check_in_assignments");

            migrationBuilder.CreateIndex(
                name: "ix_check_in_assignments_event_member",
                table: "check_in_assignments",
                column: "EventMemberId",
                filter: "\"EventMemberId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_check_in_assignments_event_member",
                table: "check_in_assignments");

            migrationBuilder.CreateIndex(
                name: "ix_check_in_assignments_active_event_member",
                table: "check_in_assignments",
                column: "EventMemberId",
                filter: "\"EventMemberId\" IS NOT NULL AND \"RevokedAt\" IS NULL");
        }
    }
}
