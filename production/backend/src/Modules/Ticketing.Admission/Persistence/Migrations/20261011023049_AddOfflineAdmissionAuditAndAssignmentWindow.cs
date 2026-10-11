using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfflineAdmissionAuditAndAssignmentWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AssignmentWindowViolation",
                table: "offline_check_in_events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "CheckedInAt",
                table: "offline_check_in_events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClockSkewSeconds",
                table: "offline_check_in_events",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "ConflictWithEventId",
                table: "offline_check_in_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TicketRevokedAtSync",
                table: "offline_check_in_events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "AssignmentValidFrom",
                table: "offline_check_in_bundles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE offline_check_in_bundles AS b
                SET "AssignmentValidFrom" = COALESCE(a."ValidFrom", b."IssuedAt")
                FROM check_in_assignments AS a
                WHERE a."Id" = b."AssignmentId";

                UPDATE offline_check_in_bundles
                SET "AssignmentValidFrom" = "IssuedAt"
                WHERE "AssignmentValidFrom" IS NULL;
                """);

            migrationBuilder.AlterColumn<DateTime>(
                name: "AssignmentValidFrom",
                table: "offline_check_in_bundles",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "offline_revoked_admissions",
                columns: table => new
                {
                    OfflineEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScannedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SyncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_revoked_admissions", x => x.OfflineEventId);
                    table.ForeignKey(
                        name: "FK_offline_revoked_admissions_offline_check_in_events_OfflineE~",
                        column: x => x.OfflineEventId,
                        principalTable: "offline_check_in_events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offline_revoked_admissions_ShowId_SyncedAt",
                table: "offline_revoked_admissions",
                columns: new[] { "ShowId", "SyncedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_offline_revoked_admissions_TicketId_SyncedAt",
                table: "offline_revoked_admissions",
                columns: new[] { "TicketId", "SyncedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offline_revoked_admissions");

            migrationBuilder.DropColumn(
                name: "AssignmentWindowViolation",
                table: "offline_check_in_events");

            migrationBuilder.DropColumn(
                name: "CheckedInAt",
                table: "offline_check_in_events");

            migrationBuilder.DropColumn(
                name: "ClockSkewSeconds",
                table: "offline_check_in_events");

            migrationBuilder.DropColumn(
                name: "ConflictWithEventId",
                table: "offline_check_in_events");

            migrationBuilder.DropColumn(
                name: "TicketRevokedAtSync",
                table: "offline_check_in_events");

            migrationBuilder.DropColumn(
                name: "AssignmentValidFrom",
                table: "offline_check_in_bundles");
        }
    }
}
