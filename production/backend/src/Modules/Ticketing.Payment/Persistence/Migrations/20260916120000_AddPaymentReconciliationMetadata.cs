using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentReconciliationMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // PAYMENT-005 — metadata retry/backoff/manual review cho reconciliation worker.
            // Cột NOT NULL có default để upgrade DB đang chạy không cần backfill thủ công.
            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciledAt", table: "payment_attempts", type: "timestamp with time zone",
                nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAt", table: "payment_attempts", type: "timestamp with time zone",
                nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttempts", table: "payment_attempts", type: "integer",
                nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNote", table: "payment_attempts", type: "character varying(500)",
                maxLength: 500, nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview", table: "payment_attempts", type: "boolean",
                nullable: false, defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciledAt", table: "payment_exceptions", type: "timestamp with time zone",
                nullable: true);
            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAt", table: "payment_exceptions", type: "timestamp with time zone",
                nullable: true);
            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttempts", table: "payment_exceptions", type: "integer",
                nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNote", table: "payment_exceptions", type: "character varying(500)",
                maxLength: 500, nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview", table: "payment_exceptions", type: "boolean",
                nullable: false, defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_payment_attempts_Provider_Status_NextReconciliationAt",
                table: "payment_attempts",
                columns: new[] { "Provider", "Status", "NextReconciliationAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_attempts_Provider_Status_NextReconciliationAt",
                table: "payment_attempts");

            migrationBuilder.DropColumn(name: "RequiresManualReview", table: "payment_exceptions");
            migrationBuilder.DropColumn(name: "ReconciliationNote", table: "payment_exceptions");
            migrationBuilder.DropColumn(name: "ReconciliationAttempts", table: "payment_exceptions");
            migrationBuilder.DropColumn(name: "NextReconciliationAt", table: "payment_exceptions");
            migrationBuilder.DropColumn(name: "LastReconciledAt", table: "payment_exceptions");

            migrationBuilder.DropColumn(name: "RequiresManualReview", table: "payment_attempts");
            migrationBuilder.DropColumn(name: "ReconciliationNote", table: "payment_attempts");
            migrationBuilder.DropColumn(name: "ReconciliationAttempts", table: "payment_attempts");
            migrationBuilder.DropColumn(name: "NextReconciliationAt", table: "payment_attempts");
            migrationBuilder.DropColumn(name: "LastReconciledAt", table: "payment_attempts");
        }
    }
}
