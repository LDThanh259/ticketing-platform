using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRefundProviderRequestId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProviderRequestId",
                table: "payment_exceptions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE payment_exceptions
                SET "ProviderRequestId" = CASE
                    WHEN "Reason" LIKE 'event_cancelled:%'
                      OR "Reason" LIKE 'show_cancelled:%'
                      OR "Reason" = 'automatic_late_success_refund'
                        THEN COALESCE("IdempotencyKey", 'refund-' || replace("Id"::text, '-', ''))
                    ELSE 'refund-' || replace("Id"::text, '-', '')
                END
                WHERE "Type" = 'RefundPendingProviderConfirmation'
                  AND "ProviderRequestId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProviderRequestId",
                table: "payment_exceptions");
        }
    }
}
