using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnforcePaymentAttemptInvariants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Build outside EF's transaction so large production tables remain writable.
            // Drop an unrecorded index from an interrupted migration run before retrying.
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS \"IX_payment_attempts_OrderId_Paid\";",
                suppressTransaction: true);
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX CONCURRENTLY \"IX_payment_attempts_OrderId_Paid\" ON \"payment_attempts\" (\"OrderId\") WHERE \"Status\" = 'Paid';",
                suppressTransaction: true);

            migrationBuilder.DropCheckConstraint(
                name: "chk_payment_attempt_amount_nonnegative",
                table: "payment_attempts");

            // Add checks without an initial table scan; new writes are protected immediately.
            // The following validation scans existing rows, so run the preflight first.
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" ADD CONSTRAINT \"chk_payment_attempt_amount_positive\" CHECK (\"AmountMinor\" > 0) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" ADD CONSTRAINT \"chk_payment_attempt_currency\" CHECK (\"Currency\" IN ('VND','USD','EUR','GBP')) NOT VALID;");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" VALIDATE CONSTRAINT \"chk_payment_attempt_amount_positive\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" VALIDATE CONSTRAINT \"chk_payment_attempt_currency\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP INDEX CONCURRENTLY IF EXISTS \"IX_payment_attempts_OrderId_Paid\";",
                suppressTransaction: true);

            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" DROP CONSTRAINT \"chk_payment_attempt_amount_positive\";");
            migrationBuilder.Sql("ALTER TABLE \"payment_attempts\" DROP CONSTRAINT \"chk_payment_attempt_currency\";");

            migrationBuilder.AddCheckConstraint(
                name: "chk_payment_attempt_amount_nonnegative",
                table: "payment_attempts",
                sql: "\"AmountMinor\" >= 0");
        }
    }
}
