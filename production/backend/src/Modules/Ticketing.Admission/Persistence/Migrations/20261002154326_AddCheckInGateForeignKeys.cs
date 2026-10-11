using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <summary>
    /// Bước 2/2 của rollout cổng: ràng <c>check_ins</c> và <c>check_in_assignments</c> vào
    /// bảng <c>gates</c> của <c>AddAdmissionGates</c>. Đây là thứ đóng khoảng trống "cổng" đã
    /// ghi ở mục 12.1 của report Phase 9.
    ///
    /// <para><b>FK composite trên (GateId, ShowId)</b> — không phải FK đơn lẻ trên GateId — là
    /// điểm mấu chốt: một dòng lịch sử chỉ được trỏ tới cổng <b>của đúng show của nó</b>, nên
    /// "cổng thuộc tổ chức nào" trả lời được bằng đường show → event → organization
    /// (<c>IShowOrganizationResolver</c>). FK đơn lẻ sẽ cho phép cặp (show A, gate của show B)
    /// và mở lại đúng lỗ hổng đã nêu.</para>
    ///
    /// <para><b>Additive, không đụng lịch sử.</b> Hai bảng đã có sẵn <c>GateId</c> và
    /// <c>ShowId</c>; migration này chỉ thêm ràng buộc. Không thêm/xoá/sửa dòng nào.</para>
    ///
    /// <para><b>Không bịa dữ liệu cũ.</b> Nếu lịch sử đang trỏ tới cổng chưa có trong bảng
    /// <c>gates</c>, migration DỪNG với thông báo nêu đúng cách khôi phục (backfill cổng thật
    /// ở bước 1 rồi chạy lại bước này) — chứ không âm thầm xoá, không tự tạo cổng, và không
    /// nhận lỗi FK chung chung khó đoán.</para>
    /// </summary>
    public partial class AddCheckInGateForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    orphan_checkins BIGINT;
                    orphan_assignments BIGINT;
                BEGIN
                    SELECT count(*) INTO orphan_checkins
                    FROM "check_ins" c
                    WHERE NOT EXISTS (
                        SELECT 1 FROM "gates" g WHERE g."Id" = c."GateId" AND g."ShowId" = c."ShowId");

                    SELECT count(*) INTO orphan_assignments
                    FROM "check_in_assignments" a
                    WHERE NOT EXISTS (
                        SELECT 1 FROM "gates" g WHERE g."Id" = a."GateId" AND g."ShowId" = a."ShowId");

                    IF orphan_checkins > 0 OR orphan_assignments > 0 THEN
                        RAISE EXCEPTION
                            'Refusing to add gate foreign keys: % check-in row(s) and % assignment row(s) reference gate ids that are not in the "gates" table. This migration does NOT invent gate rows from historical (ShowId, GateId) pairs, because a pair carries no gate name, no organization and no active state — inventing one would fabricate ownership nobody confirmed. Resolve it explicitly: INSERT the gates Operations actually used (one row per real gate, ShowId included), then re-run this migration. Historical check-in and assignment rows are never modified or deleted here.',
                            orphan_checkins, orphan_assignments;
                    END IF;
                END $$;
                """);

            // Restrict, không Cascade: cổng đã có lịch sử check-in là dữ liệu đối soát cửa,
            // không được xoá để "dọn dẹp".
            migrationBuilder.AddForeignKey(
                name: "FK_check_in_assignments_gates_GateId_ShowId",
                table: "check_in_assignments",
                columns: new[] { "GateId", "ShowId" },
                principalTable: "gates",
                principalColumns: new[] { "Id", "ShowId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_check_ins_gates_GateId_ShowId",
                table: "check_ins",
                columns: new[] { "GateId", "ShowId" },
                principalTable: "gates",
                principalColumns: new[] { "Id", "ShowId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <summary>
        /// Chỉ bỏ hai ràng buộc. Không đụng bảng <c>gates</c>, không đụng dòng lịch sử — hạ cấp bước
        /// này là đưa DB về trạng thái "có cổng nhưng chưa siết", và chạy lại thì an toàn.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_check_in_assignments_gates_GateId_ShowId",
                table: "check_in_assignments");

            migrationBuilder.DropForeignKey(
                name: "FK_check_ins_gates_GateId_ShowId",
                table: "check_ins");
        }
    }
}
