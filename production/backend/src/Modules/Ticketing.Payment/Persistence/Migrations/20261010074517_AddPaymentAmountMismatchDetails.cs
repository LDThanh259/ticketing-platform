using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentAmountMismatchDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ActualAmountMinor",
                table: "payment_exceptions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActualCurrency",
                table: "payment_exceptions",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreatedBy",
                table: "payment_exceptions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "payment_exceptions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderEventKey",
                table: "payment_exceptions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_exceptions_Type_Status_CreatedAt",
                table: "payment_exceptions",
                columns: new[] { "Type", "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_exceptions_Type_Status_CreatedAt",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "ActualAmountMinor",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "ActualCurrency",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "ProviderEventKey",
                table: "payment_exceptions");
        }
    }
}
