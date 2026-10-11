using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Notification.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationTemplateScopes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplates_Code",
                table: "NotificationTemplates");

            migrationBuilder.AddColumn<Guid>(
                name: "EventId",
                table: "NotificationTemplates",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Scope",
                table: "NotificationTemplates",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplates_Code_Scope_Event",
                table: "NotificationTemplates",
                columns: new[] { "Code", "Scope", "EventId" },
                unique: true,
                filter: "\"EventId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplates_Code_Scope_System",
                table: "NotificationTemplates",
                columns: new[] { "Code", "Scope" },
                unique: true,
                filter: "\"EventId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplates_Scope_EventId",
                table: "NotificationTemplates",
                columns: new[] { "Scope", "EventId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplates_Code_Scope_Event",
                table: "NotificationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplates_Code_Scope_System",
                table: "NotificationTemplates");

            migrationBuilder.DropIndex(
                name: "IX_NotificationTemplates_Scope_EventId",
                table: "NotificationTemplates");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "NotificationTemplates");

            migrationBuilder.DropColumn(
                name: "Scope",
                table: "NotificationTemplates");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationTemplates_Code",
                table: "NotificationTemplates",
                column: "Code",
                unique: true);
        }
    }
}
