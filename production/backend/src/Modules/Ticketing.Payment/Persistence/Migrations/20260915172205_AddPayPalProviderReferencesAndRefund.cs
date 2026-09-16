using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPayPalProviderReferencesAndRefund : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Provider", table: "payment_attempts", type: "character varying(32)",
                maxLength: 32, nullable: false, defaultValue: "VNPay");
            migrationBuilder.AddColumn<string>(
                name: "ProviderTransactionReference", table: "payment_attempts", type: "character varying(100)",
                maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "ProviderRefundReference",
                table: "payment_exceptions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProviderRefundReference",
                table: "payment_exceptions");
            migrationBuilder.DropColumn(name: "ProviderTransactionReference", table: "payment_attempts");
            migrationBuilder.DropColumn(name: "Provider", table: "payment_attempts");

        }
    }
}
