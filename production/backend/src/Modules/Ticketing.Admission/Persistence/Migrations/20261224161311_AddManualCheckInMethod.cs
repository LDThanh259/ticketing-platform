using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <summary>
    /// Ghi nhận cách check-in (QR, offline, thủ công) và cho phép check-in thủ công của Ban tổ
    /// chức không gắn cổng. Dòng cũ có <c>SourceEventId</c> là lượt quét offline thắng.
    /// </summary>
    public partial class AddManualCheckInMethod : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "GateId",
                table: "check_ins",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "check_ins",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Qr");

            migrationBuilder.Sql(
                """UPDATE check_ins SET "Method" = 'Offline' WHERE "SourceEventId" IS NOT NULL;""");

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_ins_gate_required_unless_manual",
                table: "check_ins",
                sql: "\"Method\" = 'Manual' OR \"GateId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Check-in thủ công không có cổng; hạ cấp mà xoá chúng là mất dấu vé đã vào cửa.
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM check_ins WHERE "GateId" IS NULL) THEN
                        RAISE EXCEPTION 'check_ins has manual check-ins without a gate; resolve them before rolling back AddManualCheckInMethod.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_check_ins_gate_required_unless_manual",
                table: "check_ins");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "check_ins");

            migrationBuilder.AlterColumn<Guid>(
                name: "GateId",
                table: "check_ins",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
