using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ValidatePaymentFinancialChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" VALIDATE CONSTRAINT \"chk_payment_exception_actual_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" VALIDATE CONSTRAINT \"chk_payment_exception_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" VALIDATE CONSTRAINT \"chk_payment_exception_status\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" VALIDATE CONSTRAINT \"chk_payment_attempt_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" VALIDATE CONSTRAINT \"chk_payment_attempt_status\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" DROP CONSTRAINT \"chk_payment_attempt_status\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" ADD CONSTRAINT \"chk_payment_attempt_status\" CHECK (\"Status\" IN ('Pending','Paid','Expired','Refunded','UnknownPendingReconciliation')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" DROP CONSTRAINT \"chk_payment_attempt_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" ADD CONSTRAINT \"chk_payment_attempt_amount_nonnegative\" CHECK (\"AmountMinor\" >= 0) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" DROP CONSTRAINT \"chk_payment_exception_status\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" ADD CONSTRAINT \"chk_payment_exception_status\" CHECK (\"Status\" IN ('Pending','Resolved','Refunded')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" DROP CONSTRAINT \"chk_payment_exception_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" ADD CONSTRAINT \"chk_payment_exception_amount_nonnegative\" CHECK (\"AmountMinor\" >= 0) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" DROP CONSTRAINT \"chk_payment_exception_actual_amount_nonnegative\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_exceptions\" ADD CONSTRAINT \"chk_payment_exception_actual_amount_nonnegative\" CHECK (\"ActualAmountMinor\" IS NULL OR \"ActualAmountMinor\" >= 0) NOT VALID;");
        }
    }
}
