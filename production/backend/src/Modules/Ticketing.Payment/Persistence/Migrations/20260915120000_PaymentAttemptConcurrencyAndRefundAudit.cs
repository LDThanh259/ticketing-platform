using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations;

public partial class PaymentAttemptConcurrencyAndRefundAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "IdempotencyKey",
            table: "payment_exceptions",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Reason",
            table: "payment_exceptions",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE payment_attempts older
            SET "Status" = 'UnknownPendingReconciliation'
            WHERE older."Status" = 'Pending'
              AND EXISTS (
                  SELECT 1
                  FROM payment_attempts newer
                  WHERE newer."OrderId" = older."OrderId"
                    AND newer."Status" = 'Pending'
                    AND newer."CreatedAt" > older."CreatedAt"
              );
            """);

        migrationBuilder.CreateIndex(
            name: "IX_payment_attempts_OrderId_Pending",
            table: "payment_attempts",
            column: "OrderId",
            unique: true,
            filter: "\"Status\" = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type_IdempotencyKey",
            table: "payment_exceptions",
            columns: new[] { "PaymentAttemptId", "Type", "IdempotencyKey" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_payment_attempts_OrderId_Pending",
            table: "payment_attempts");

        migrationBuilder.DropIndex(
            name: "IX_payment_exceptions_PaymentAttemptId_Type_IdempotencyKey",
            table: "payment_exceptions");

        migrationBuilder.DropColumn(
            name: "IdempotencyKey",
            table: "payment_exceptions");

        migrationBuilder.DropColumn(
            name: "Reason",
            table: "payment_exceptions");
    }
}
