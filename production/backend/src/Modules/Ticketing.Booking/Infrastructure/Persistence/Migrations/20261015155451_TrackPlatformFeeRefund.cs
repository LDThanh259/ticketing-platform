using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TrackPlatformFeeRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PlatformFeeRefundedMinor",
                table: "orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddCheckConstraint(
                name: "chk_order_financial_snapshot",
                table: "orders",
                sql: "\"TicketSubtotalMinor\" >= 0 AND \"PlatformFeeMinor\" >= 0 AND \"PlatformFeeRefundedMinor\" >= 0 AND \"PlatformFeeRefundedMinor\" <= \"PlatformFeeMinor\" AND \"VatOnFeeMinor\" >= 0 AND \"BuyerTotalMinor\" >= 0 AND \"FeePolicyVersion\" >= 0 AND \"AmountMinor\" = \"TicketSubtotalMinor\" AND \"FeeBearer\" = 'Organizer' AND \"BuyerTotalMinor\" = \"TicketSubtotalMinor\"");

            migrationBuilder.AddCheckConstraint(
                name: "chk_order_payout_confirmation",
                table: "orders",
                sql: "\"PayoutStatus\" <> 'PayoutConfirmed' OR (\"PayoutReference\" IS NOT NULL AND \"PayoutReference\" <> '' AND \"PayoutConfirmedBy\" IS NOT NULL AND \"PayoutConfirmedAt\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_order_financial_snapshot",
                table: "orders");

            migrationBuilder.DropCheckConstraint(
                name: "chk_order_payout_confirmation",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PlatformFeeRefundedMinor",
                table: "orders");
        }
    }
}
