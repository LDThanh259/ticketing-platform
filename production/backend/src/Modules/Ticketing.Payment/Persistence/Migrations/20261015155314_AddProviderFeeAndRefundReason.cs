using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProviderFeeAndRefundReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RefundReason",
                table: "payment_exceptions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundReason",
                table: "payment_attempts",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "provider_fee_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentAttemptId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: true),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_provider_fee_records", x => x.Id);
                    table.CheckConstraint("chk_provider_fee_amount_status", "(\"Status\" = 'Unknown' AND \"AmountMinor\" IS NULL) OR (\"Status\" IN ('Reported','Reconciled') AND \"AmountMinor\" IS NOT NULL AND \"AmountMinor\" >= 0 AND \"Source\" IS NOT NULL AND \"Source\" <> '' AND \"ReferenceId\" IS NOT NULL AND \"ReferenceId\" <> '' AND \"ReportedAt\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_provider_fee_records_payment_attempts_PaymentAttemptId",
                        column: x => x.PaymentAttemptId,
                        principalTable: "payment_attempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO "provider_fee_records" ("Id", "PaymentAttemptId", "AmountMinor", "Currency", "Status")
                SELECT gen_random_uuid(), "Id", NULL, "Currency", 'Unknown'
                FROM "payment_attempts"
                """);

            migrationBuilder.CreateIndex(
                name: "IX_provider_fee_records_PaymentAttemptId",
                table: "provider_fee_records",
                column: "PaymentAttemptId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_provider_fee_records_Status_ReportedAt",
                table: "provider_fee_records",
                columns: new[] { "Status", "ReportedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "provider_fee_records");

            migrationBuilder.DropColumn(
                name: "RefundReason",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "RefundReason",
                table: "payment_attempts");
        }
    }
}
