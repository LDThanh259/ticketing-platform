using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUnresolvedPaymentAttemptOrderIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_attempts_OrderId_Pending",
                table: "payment_attempts");

            migrationBuilder.CreateIndex(
                name: "IX_payment_attempts_OrderId_Unresolved",
                table: "payment_attempts",
                column: "OrderId",
                unique: true,
                filter: "\"Status\" IN ('Pending','UnknownPendingReconciliation')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_attempts_OrderId_Unresolved",
                table: "payment_attempts");

            migrationBuilder.CreateIndex(
                name: "IX_payment_attempts_OrderId_Pending",
                table: "payment_attempts",
                column: "OrderId",
                unique: true,
                filter: "\"Status\" = 'Pending'");
        }
    }
}
