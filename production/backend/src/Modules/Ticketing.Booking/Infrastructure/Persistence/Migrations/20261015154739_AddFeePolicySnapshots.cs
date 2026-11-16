using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFeePolicySnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "BuyerTotalMinor",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FeeBearer",
                table: "orders",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FeeCalculationParametersJson",
                table: "orders",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FeePolicyId",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FeePolicyVersion",
                table: "orders",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FeeRoundingMode",
                table: "orders",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "OrganizerPayableMinor",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutConfirmedAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayoutConfirmedBy",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutReconciledAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayoutReconciledBy",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayoutReference",
                table: "orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutScheduledAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayoutScheduledBy",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayoutStatus",
                table: "orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PlatformFeeMinor",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundFeeRulesJson",
                table: "orders",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TicketSubtotalMinor",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "VatOnFeeMinor",
                table: "orders",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "fee_policies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FeeType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    PercentageRate = table.Column<decimal>(type: "numeric", nullable: true),
                    FixedPerOrderMinor = table.Column<long>(type: "bigint", nullable: true),
                    MinimumFeeMinor = table.Column<long>(type: "bigint", nullable: true),
                    MaximumFeeMinor = table.Column<long>(type: "bigint", nullable: true),
                    VatEnabled = table.Column<bool>(type: "boolean", nullable: true),
                    VatRate = table.Column<decimal>(type: "numeric", nullable: true),
                    RoundingMode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CurrencyCodesJson = table.Column<string>(type: "jsonb", nullable: false),
                    FeeBearer = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    RefundFeeRulesJson = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ChangeNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_policies", x => x.Id);
                    table.CheckConstraint("chk_fee_policy_fixed_nonnegative", "\"FixedPerOrderMinor\" IS NULL OR \"FixedPerOrderMinor\" >= 0");
                    table.CheckConstraint("chk_fee_policy_max_nonnegative", "\"MaximumFeeMinor\" IS NULL OR \"MaximumFeeMinor\" >= 0");
                    table.CheckConstraint("chk_fee_policy_min_nonnegative", "\"MinimumFeeMinor\" IS NULL OR \"MinimumFeeMinor\" >= 0");
                    table.CheckConstraint("chk_fee_policy_percentage", "\"PercentageRate\" IS NULL OR (\"PercentageRate\" >= 0 AND \"PercentageRate\" <= 100)");
                    table.CheckConstraint("chk_fee_policy_vat_rate", "\"VatRate\" IS NULL OR (\"VatRate\" >= 0 AND \"VatRate\" <= 100)");
                });

            migrationBuilder.InsertData(
                table: "fee_policies",
                columns: new[] { "Id", "Version", "Status", "EffectiveFrom", "FeeType", "FixedPerOrderMinor", "VatEnabled", "RoundingMode", "CurrencyCodesJson", "FeeBearer", "CreatedAt", "ChangeNote" },
                values: new object[] { new Guid("a4f13f63-8128-4cbe-a3df-4cb173ff1c20"), 0, "Retired", new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Utc), "FixedPerOrder", 0L, false, "HalfUp", "[]", "Organizer", new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Utc), "legacy-zero: historical orders are not recalculated" });

            migrationBuilder.Sql("""
                UPDATE "orders"
                SET "TicketSubtotalMinor" = "AmountMinor",
                    "PlatformFeeMinor" = 0,
                    "VatOnFeeMinor" = 0,
                    "BuyerTotalMinor" = "AmountMinor",
                    "FeeBearer" = 'Organizer',
                    "FeePolicyId" = 'a4f13f63-8128-4cbe-a3df-4cb173ff1c20',
                    "FeePolicyVersion" = 0
                """);

            migrationBuilder.CreateIndex(
                name: "IX_orders_FeePolicyId",
                table: "orders",
                column: "FeePolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_fee_policies_Status",
                table: "fee_policies",
                column: "Status",
                unique: true,
                filter: "\"Status\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_fee_policies_Version",
                table: "fee_policies",
                column: "Version",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_orders_fee_policies_FeePolicyId",
                table: "orders",
                column: "FeePolicyId",
                principalTable: "fee_policies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_fee_policies_FeePolicyId",
                table: "orders");

            migrationBuilder.DropTable(
                name: "fee_policies");

            migrationBuilder.DropIndex(
                name: "IX_orders_FeePolicyId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "BuyerTotalMinor",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "FeeBearer",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "FeeCalculationParametersJson",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "FeePolicyId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "FeePolicyVersion",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "FeeRoundingMode",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "OrganizerPayableMinor",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutConfirmedAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutConfirmedBy",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutReconciledAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutReconciledBy",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutReference",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutScheduledAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutScheduledBy",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PayoutStatus",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PlatformFeeMinor",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "RefundFeeRulesJson",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TicketSubtotalMinor",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "VatOnFeeMinor",
                table: "orders");
        }
    }
}
