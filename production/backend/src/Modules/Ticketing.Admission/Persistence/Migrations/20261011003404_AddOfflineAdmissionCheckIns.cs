using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfflineAdmissionCheckIns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceEventId",
                table: "check_ins",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "offline_check_in_bundles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentValidUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_check_in_bundles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offline_check_in_bundles_gates_GateId_ShowId",
                        columns: x => new { x.GateId, x.ShowId },
                        principalTable: "gates",
                        principalColumns: new[] { "Id", "ShowId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offline_check_in_bundle_tickets",
                columns: table => new
                {
                    BundleId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenVersion = table.Column<int>(type: "integer", nullable: false),
                    SeatLabel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SectionId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_check_in_bundle_tickets", x => new { x.BundleId, x.TicketId });
                    table.ForeignKey(
                        name: "FK_offline_check_in_bundle_tickets_offline_check_in_bundles_Bu~",
                        column: x => x.BundleId,
                        principalTable: "offline_check_in_bundles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_offline_check_in_bundle_tickets_tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offline_check_in_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BundleId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    GateId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScannedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SyncedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_check_in_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_offline_check_in_events_gates_GateId_ShowId",
                        columns: x => new { x.GateId, x.ShowId },
                        principalTable: "gates",
                        principalColumns: new[] { "Id", "ShowId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offline_check_in_events_offline_check_in_bundles_BundleId",
                        column: x => x.BundleId,
                        principalTable: "offline_check_in_bundles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offline_check_in_events_tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_bundle_tickets_TicketId",
                table: "offline_check_in_bundle_tickets",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_bundles_GateId_ShowId",
                table: "offline_check_in_bundles",
                columns: new[] { "GateId", "ShowId" });

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_bundles_StaffUserId_ExpiresAt",
                table: "offline_check_in_bundles",
                columns: new[] { "StaffUserId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_events_BundleId",
                table: "offline_check_in_events",
                column: "BundleId");

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_events_GateId_ShowId",
                table: "offline_check_in_events",
                columns: new[] { "GateId", "ShowId" });

            migrationBuilder.CreateIndex(
                name: "IX_offline_check_in_events_TicketId_ScannedAt",
                table: "offline_check_in_events",
                columns: new[] { "TicketId", "ScannedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offline_check_in_bundle_tickets");

            migrationBuilder.DropTable(
                name: "offline_check_in_events");

            migrationBuilder.DropTable(
                name: "offline_check_in_bundles");

            migrationBuilder.DropColumn(
                name: "SourceEventId",
                table: "check_ins");
        }
    }
}
