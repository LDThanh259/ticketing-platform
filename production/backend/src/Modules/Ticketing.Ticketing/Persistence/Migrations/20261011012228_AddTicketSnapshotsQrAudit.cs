using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketSnapshotsQrAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EventName",
                table: "tickets",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastQrIssuedAt",
                table: "tickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "QrIssueCount",
                table: "tickets",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShowStartAt",
                table: "tickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueName",
                table: "tickets",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql("""
                ALTER TABLE "tickets"
                    ADD CONSTRAINT chk_ticket_status CHECK ("Status" IN ('Issued', 'Revoked')) NOT VALID;
                ALTER TABLE "tickets" VALIDATE CONSTRAINT chk_ticket_status;
                ALTER TABLE "tickets"
                    ADD CONSTRAINT chk_ticket_token_version CHECK ("TokenVersion" >= 1) NOT VALID;
                ALTER TABLE "tickets" VALIDATE CONSTRAINT chk_ticket_token_version;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_ticket_status",
                table: "tickets");

            migrationBuilder.DropCheckConstraint(
                name: "chk_ticket_token_version",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "EventName",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "LastQrIssuedAt",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "QrIssueCount",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "ShowStartAt",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "VenueName",
                table: "tickets");
        }
    }
}
