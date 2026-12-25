using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEventMembers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "event_members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    organization_membership_generation = table.Column<int>(type: "integer", nullable: true),
                    invitation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    assigned_by = table.Column<Guid>(type: "uuid", nullable: false),
                    joined_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    revoked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    revoke_reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    row_version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("event_members_pkey", x => x.id);
                    table.CheckConstraint("event_members_generation_chk", "(source = 'internal' AND organization_membership_generation IS NOT NULL AND organization_membership_generation >= 1) OR (source = 'external' AND organization_membership_generation IS NULL)");
                    table.CheckConstraint("event_members_revoke_chk", "(revoked_at IS NULL) = (revoke_reason IS NULL)");
                    table.CheckConstraint("event_members_revoke_reason_chk", "revoke_reason IS NULL OR revoke_reason IN ('manual', 'expired', 'org_left', 'replaced', 'role_removed')");
                    table.CheckConstraint("event_members_source_chk", "source IN ('internal', 'external')");
                    table.ForeignKey(
                        name: "event_members_event_id_fkey",
                        column: x => x.event_id,
                        principalTable: "events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "event_member_roles",
                columns: table => new
                {
                    event_member_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    assigned_by = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("event_member_roles_pkey", x => new { x.event_member_id, x.role_code });
                    table.CheckConstraint("event_member_roles_role_chk", "role_code IN ('event_manager', 'event_sales', 'event_accountant', 'event_gate_manager', 'event_scanner')");
                    table.ForeignKey(
                        name: "event_member_roles_event_member_id_fkey",
                        column: x => x.event_member_id,
                        principalTable: "event_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "event_member_roles_role_idx",
                table: "event_member_roles",
                column: "role_code");

            migrationBuilder.CreateIndex(
                name: "event_members_event_active_idx",
                table: "event_members",
                column: "event_id",
                filter: "revoked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "event_members_event_user_active_uq",
                table: "event_members",
                columns: new[] { "event_id", "user_id" },
                unique: true,
                filter: "revoked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "event_members_expires_active_idx",
                table: "event_members",
                column: "expires_at",
                filter: "revoked_at IS NULL AND expires_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "event_members_user_active_idx",
                table: "event_members",
                column: "user_id",
                filter: "revoked_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "event_member_roles");

            migrationBuilder.DropTable(
                name: "event_members");
        }
    }
}
