using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ValidateOrderFinancialChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"orders\" VALIDATE CONSTRAINT \"chk_order_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"orders\" VALIDATE CONSTRAINT \"chk_order_status\";");
            migrationBuilder.Sql("ALTER TABLE \"order_items\" VALIDATE CONSTRAINT \"chk_order_item_quantity_positive\";");
            migrationBuilder.Sql("ALTER TABLE \"order_items\" VALIDATE CONSTRAINT \"chk_order_item_unit_price_nonnegative\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"order_items\" DROP CONSTRAINT \"chk_order_item_unit_price_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"order_items\" ADD CONSTRAINT \"chk_order_item_unit_price_nonnegative\" CHECK (\"UnitPriceMinor\" >= 0) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"order_items\" DROP CONSTRAINT \"chk_order_item_quantity_positive\";");
            migrationBuilder.Sql("ALTER TABLE \"order_items\" ADD CONSTRAINT \"chk_order_item_quantity_positive\" CHECK (\"Quantity\" > 0) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"orders\" DROP CONSTRAINT \"chk_order_status\";");
            migrationBuilder.Sql("ALTER TABLE \"orders\" ADD CONSTRAINT \"chk_order_status\" CHECK (\"Status\" IN ('PendingPayment','Paid','Expired','Cancelled','LateSuccessRefundPending','Refunded','RefundPending')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"orders\" DROP CONSTRAINT \"chk_order_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"orders\" ADD CONSTRAINT \"chk_order_amount_nonnegative\" CHECK (\"AmountMinor\" >= 0) NOT VALID;");
        }
    }
}
