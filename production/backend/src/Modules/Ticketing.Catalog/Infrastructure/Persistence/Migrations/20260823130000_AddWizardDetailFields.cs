using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWizardDetailFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── events: wizard step 1 (banner mobile) ──
            migrationBuilder.AddColumn<Guid>(
                name: "BannerMobileMediaId",
                table: "events",
                type: "uuid",
                nullable: true);

            // ── events: wizard step 3 (settings) ──
            migrationBuilder.AddColumn<string>(
                name: "DeliveryMode",
                table: "events",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundPolicy",
                table: "events",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportContactName",
                table: "events",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportContactPhone",
                table: "events",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoKeywords",
                table: "events",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // ── events: wizard step 4 (bank info) ──
            migrationBuilder.AddColumn<string>(
                name: "BankName",
                table: "events",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccountNumber",
                table: "events",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccountHolder",
                table: "events",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankBranch",
                table: "events",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            // ── ticket_types: wizard step 2 (description + image) ──
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "ticket_types",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ImageMediaId",
                table: "ticket_types",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImageMediaId",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "BankBranch",
                table: "events");

            migrationBuilder.DropColumn(
                name: "BankAccountHolder",
                table: "events");

            migrationBuilder.DropColumn(
                name: "BankAccountNumber",
                table: "events");

            migrationBuilder.DropColumn(
                name: "BankName",
                table: "events");

            migrationBuilder.DropColumn(
                name: "SeoKeywords",
                table: "events");

            migrationBuilder.DropColumn(
                name: "SupportContactPhone",
                table: "events");

            migrationBuilder.DropColumn(
                name: "SupportContactName",
                table: "events");

            migrationBuilder.DropColumn(
                name: "RefundPolicy",
                table: "events");

            migrationBuilder.DropColumn(
                name: "DeliveryMode",
                table: "events");

            migrationBuilder.DropColumn(
                name: "BannerMobileMediaId",
                table: "events");
        }
    }
}
