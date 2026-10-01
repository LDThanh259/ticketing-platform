using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <summary>
    /// TICKETING-003 — thu hồi vé. Migration ADDITIVE: hai cột nullable nên mọi vé đã phát
    /// hành giữ nguyên (revoked_at = NULL = còn hiệu lực), không cần backfill.
    ///
    /// <para>Rollback: <c>Down</c> XÓA <c>revoked_at</c>/<c>revoke_reason</c> ⇒ mất dấu vết
    /// thu hồi của những vé đã thu hồi thật. Vì vậy rollback production phải ưu tiên
    /// roll-forward hoặc rollback binary giữ nguyên schema; chỉ chạy <c>Down</c> trên DB
    /// scratch rỗng.</para>
    /// </summary>
    public partial class AddTicketRevocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RevokedAt",
                table: "tickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RevokeReason",
                table: "tickets",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tickets_ShowId_Status",
                table: "tickets",
                columns: new[] { "ShowId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tickets_ShowId_Status",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "RevokedAt",
                table: "tickets");

            migrationBuilder.DropColumn(
                name: "RevokeReason",
                table: "tickets");
        }
    }
}