using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AcknowledgePaymentManualReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ManualReviewAcknowledgedAt",
                table: "payment_exceptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManualReviewAcknowledgedBy",
                table: "payment_exceptions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManualReviewAcknowledgedAt",
                table: "payment_exceptions");

            migrationBuilder.DropColumn(
                name: "ManualReviewAcknowledgedBy",
                table: "payment_exceptions");
        }
    }
}
