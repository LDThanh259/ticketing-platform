using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckInAssignmentEventMember : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EventMemberId",
                table: "check_in_assignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_check_in_assignments_active_event_member",
                table: "check_in_assignments",
                column: "EventMemberId",
                filter: "\"EventMemberId\" IS NOT NULL AND \"RevokedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_check_in_assignments_active_event_member",
                table: "check_in_assignments");

            migrationBuilder.DropColumn(
                name: "EventMemberId",
                table: "check_in_assignments");
        }
    }
}
