using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketQrIssueAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ticket_qr_issue_audits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenVersion = table.Column<int>(type: "integer", nullable: false),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ticket_qr_issue_audits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ticket_qr_issue_audits_tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ticket_qr_issue_audits_ActorId_IssuedAt",
                table: "ticket_qr_issue_audits",
                columns: new[] { "ActorId", "IssuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ticket_qr_issue_audits_TicketId_IssuedAt",
                table: "ticket_qr_issue_audits",
                columns: new[] { "TicketId", "IssuedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ticket_qr_issue_audits");
        }
    }
}
