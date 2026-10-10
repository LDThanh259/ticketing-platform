using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCancelledOrderStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE \"orders\" SET \"Status\" = 'Expired' WHERE \"Status\" = 'Cancelled';");
            migrationBuilder.Sql("ALTER TABLE \"orders\" DROP CONSTRAINT \"chk_order_status\";");
            migrationBuilder.Sql("ALTER TABLE \"orders\" ADD CONSTRAINT \"chk_order_status\" CHECK (\"Status\" IN ('PendingPayment','Paid','Expired','LateSuccessRefundPending','Refunded','RefundPending')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"orders\" VALIDATE CONSTRAINT \"chk_order_status\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"orders\" DROP CONSTRAINT \"chk_order_status\";");
            migrationBuilder.Sql("ALTER TABLE \"orders\" ADD CONSTRAINT \"chk_order_status\" CHECK (\"Status\" IN ('PendingPayment','Paid','Expired','Cancelled','LateSuccessRefundPending','Refunded','RefundPending')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"orders\" VALIDATE CONSTRAINT \"chk_order_status\";");
        }
    }
}
