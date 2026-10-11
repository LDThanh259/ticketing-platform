using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScanAttemptAuditAndActiveAssignmentConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM check_in_assignments
                        WHERE "RevokedAt" IS NULL
                        GROUP BY "StaffUserId", "ShowId", "GateId"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'Duplicate active check-in assignments exist; resolve them before applying ux_check_in_assignments_active_staff_show_gate.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "ix_check_in_assignments_Staff_Show_Gate",
                table: "check_in_assignments");

            migrationBuilder.AddColumn<string>(
                name: "DeviceId",
                table: "offline_check_in_events",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "scan_attempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TokenFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ClientIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AttemptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scan_attempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_check_in_assignments_active_staff_show_gate",
                table: "check_in_assignments",
                columns: new[] { "StaffUserId", "ShowId", "GateId" },
                unique: true,
                filter: "\"RevokedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_scan_attempts_AttemptedAt",
                table: "scan_attempts",
                column: "AttemptedAt");

            migrationBuilder.CreateIndex(
                name: "IX_scan_attempts_TicketId_AttemptedAt",
                table: "scan_attempts",
                columns: new[] { "TicketId", "AttemptedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "scan_attempts");

            migrationBuilder.DropIndex(
                name: "ux_check_in_assignments_active_staff_show_gate",
                table: "check_in_assignments");

            migrationBuilder.DropColumn(
                name: "DeviceId",
                table: "offline_check_in_events");

            migrationBuilder.CreateIndex(
                name: "ix_check_in_assignments_Staff_Show_Gate",
                table: "check_in_assignments",
                columns: new[] { "StaffUserId", "ShowId", "GateId" });
        }
    }
}
