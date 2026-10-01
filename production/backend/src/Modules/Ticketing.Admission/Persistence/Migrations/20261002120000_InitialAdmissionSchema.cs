using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <summary>
    /// ADMISSION-001..003 — schema check-in: <c>check_ins</c> (chỉ kết quả Accepted),
    /// <c>check_in_idempotency_records</c> (idempotency riêng của Admission) và
    /// <c>check_in_assignments</c> (D8 Option B).
    ///
    /// <para><b>Thứ tự migrate bắt buộc: Booking → Ticketing → Admission.</b> <c>check_ins</c>
    /// có FK thật sang <c>tickets</c> (bảng Ticketing sở hữu, chỉ là principal
    /// <c>ExcludeFromMigrations</c> nên migration này KHÔNG tạo/nhân bản bảng đó). DB sạch
    /// chưa có <c>tickets</c> thì FK không tạo được — <c>BootstrapPersistenceAsync</c> giữ
    /// đúng thứ tự này và test migration chạy theo cùng thứ tự.</para>
    ///
    /// <para><b>Rollback (Down) là destructive:</b> xoá cả ba bảng cùng mọi dòng check-in đã
    /// ghi. Production đã có dữ liệu thì KHÔNG chạy Down — ưu tiên roll-forward hoặc rollback
    /// binary giữ nguyên schema; chỉ chạy Down trên DB scratch rỗng (runbook Phase 9).</para>
    /// </summary>
    public partial class InitialAdmissionSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "check_in_assignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Permission = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ValidUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    GrantedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_check_in_assignments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "check_in_idempotency_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: true),
                    ResponseBody = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_check_in_idempotency_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "check_ins",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeatLabel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CheckedInAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_check_ins", x => x.Id);
                    table.ForeignKey(
                        name: "FK_check_ins_tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_check_in_assignments_OrganizationId_ShowId",
                table: "check_in_assignments",
                columns: new[] { "OrganizationId", "ShowId" });

            migrationBuilder.CreateIndex(
                name: "ix_check_in_assignments_Staff_Show_Gate",
                table: "check_in_assignments",
                columns: new[] { "StaffUserId", "ShowId", "GateId" });

            migrationBuilder.CreateIndex(
                name: "IX_check_in_idempotency_records_Status_CompletedAt",
                table: "check_in_idempotency_records",
                columns: new[] { "Status", "CompletedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_check_in_idempotency_Scope_Staff_Show_Key",
                table: "check_in_idempotency_records",
                columns: new[] { "Scope", "StaffUserId", "ShowId", "KeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_check_ins_ShowId_GateId_CheckedInAt",
                table: "check_ins",
                columns: new[] { "ShowId", "GateId", "CheckedInAt" });

            migrationBuilder.CreateIndex(
                name: "IX_check_ins_StaffUserId_CheckedInAt",
                table: "check_ins",
                columns: new[] { "StaffUserId", "CheckedInAt" });

            migrationBuilder.CreateIndex(
                name: "IX_check_ins_TicketId",
                table: "check_ins",
                column: "TicketId",
                unique: true);
        }

        /// <summary>
        /// <c>Down</c> có CHẶN: nếu còn dòng check-in hoặc assignment thì ném lỗi thay vì xoá.
        ///
        /// <para>Vì sao chặn thay vì cảnh báo: <c>check_ins</c> là lịch sử cửa — mất là mất dữ
        /// liệu vận hành (đã ai vào cổng, lúc nào, ở cổng nào) và không dựng lại được từ vé.
        /// Một lệnh rollback chạy nhầm trên staging/production sẽ xoá sạch mà vẫn trả về exit 0,
        /// kiểu lỗi tệ nhất trong vận hành. Ném lỗi biến nó thành thao tác phải có người cố ý
        /// bỏ guard (và khi đó đã có dấu vết trong log).</para>
        ///
        /// <para>Đường lùi an toàn vẫn là roll-forward hoặc rollback binary giữ nguyên schema.</para>
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "check_ins" LIMIT 1) OR
                       EXISTS (SELECT 1 FROM "check_in_assignments" LIMIT 1) THEN
                        RAISE EXCEPTION
                            'Refusing to drop Admission tables: check-in history or staff assignments exist. '
                            'Roll forward, or roll back the binary while keeping the schema.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "check_in_assignments");

            migrationBuilder.DropTable(
                name: "check_in_idempotency_records");

            migrationBuilder.DropTable(
                name: "check_ins");
        }
    }
}
