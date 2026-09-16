using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations;

public partial class UniquePaymentExceptions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM payment_exceptions older
            USING payment_exceptions newer
            WHERE older."PaymentAttemptId" = newer."PaymentAttemptId"
              AND older."Type" = newer."Type"
              AND older."Id" > newer."Id";
            """);

        migrationBuilder.DropIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type",
            table: "payment_exceptions");

        migrationBuilder.CreateIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type",
            table: "payment_exceptions",
            columns: new[] { "PaymentAttemptId", "Type" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type",
            table: "payment_exceptions");

        migrationBuilder.CreateIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type",
            table: "payment_exceptions",
            columns: new[] { "PaymentAttemptId", "Type" });
    }
}
