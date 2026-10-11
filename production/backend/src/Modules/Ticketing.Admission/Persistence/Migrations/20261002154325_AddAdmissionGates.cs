using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <summary>
    /// Bước 1/2 của rollout cổng: tạo bảng <c>gates</c> và index, CHƯA đặt FK.
    ///
    /// <para><b>Vì sao tách khỏi bước đặt FK.</b> Nếu gộp, khi gặp lịch sử trỏ tới cổng chưa
    /// có, migration buộc phải dừng lại — nhưng bảng <c>gates</c> nằm trong cùng transaction
    /// nên cũng bị rollback, và người vận hành không còn chỗ nào để điền cổng thật. Đường
    /// khôi phục trở thành bế tắc. Tách bước thì bảng có sẵn để backfill, rồi bước 2 mới
    /// siết FK.</para>
    ///
    /// <para>Bước này chạy được trên DB có hay không có lịch sử, và bảng tạo ra RỖNG: không
    /// sinh cổng nào. Cặp (ShowId, GateId) trong lịch sử không suy ra được tên cổng, tổ chức,
    /// hay cổng đó còn dùng hay không — bịa ra là bịa ownership.</para>
    ///
    /// <para><b>Rollout nhiều bước:</b> (1) migration này, (2) nếu có lịch sử thì backfill
    /// đúng những cổng Operations thật sự đã dùng, (3) <c>AddCheckInGateForeignKeys</c>.</para>
    /// </summary>
    public partial class AddAdmissionGates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_gates", x => x.Id);
                    // Principal key phụ cho FK composite (GateId, ShowId) của bước 2:
                    // PostgreSQL chỉ nhận một UNIQUE constraint làm cột tham chiếu.
                    table.UniqueConstraint("AK_gates_Id_ShowId", x => new { x.Id, x.ShowId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_check_ins_GateId_ShowId",
                table: "check_ins",
                columns: new[] { "GateId", "ShowId" });

            migrationBuilder.CreateIndex(
                name: "IX_check_in_assignments_GateId_ShowId",
                table: "check_in_assignments",
                columns: new[] { "GateId", "ShowId" });

            migrationBuilder.CreateIndex(
                name: "IX_gates_ShowId_Status",
                table: "gates",
                columns: new[] { "ShowId", "Status" });

            // Mã cổng trùng trong CÙNG một show bị từ chối. Cùng mã ở hai show khác nhau thì hợp lệ:
            // danh tính cổng là (ShowId, Code), mỗi suất diễn có bố trí cổng riêng.
            migrationBuilder.CreateIndex(
                name: "ux_gates_ShowId_Code",
                table: "gates",
                columns: new[] { "ShowId", "Code" },
                unique: true);
        }

        /// <summary>
        /// Hạ cấp bảng <c>gates</c>. <b>Không đụng lịch sử</b>: các cột <c>GateId</c>/<c>ShowId</c>
        /// của <c>check_ins</c> và <c>check_in_assignments</c> còn nguyên, dòng dữ liệu còn nguyên.
        ///
        /// <para>Nhưng CHẶN khi bảng còn dòng. Lý do không phải "sợ mất dữ liệu" — dữ liệu cổng
        /// là cấu hình, dựng lại được — mà vì hạ cấp xong rồi chạy lại (roll-forward) sẽ tạo
        /// bảng <c>gates</c> RỖNG, còn lịch sử vẫn trỏ tới cổng không còn tồn tại: lần chạy kế
        /// tiếp gãy ngay trên dữ liệu mà lần hạ cấp này tạo ra. Đường lùi an toàn là
        /// roll-forward, hoặc rollback binary GIỮ NGUYÊN schema.</para>
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "gates" LIMIT 1) THEN
                        RAISE EXCEPTION
                            'Refusing to drop the "gates" table: it still has rows. Re-applying the gate migrations would recreate an EMPTY gates table while historical check-in and assignment rows keep pointing at gates that no longer exist, so the roll-forward would fail on data this rollback just orphaned. Roll forward instead, or roll back the binary while keeping the schema.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "gates");

            migrationBuilder.DropIndex(
                name: "IX_check_ins_GateId_ShowId",
                table: "check_ins");

            migrationBuilder.DropIndex(
                name: "IX_check_in_assignments_GateId_ShowId",
                table: "check_in_assignments");
        }
    }
}
