using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderShowContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EventId",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShowEndAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShowId",
                table: "orders",
                type: "uuid",
                nullable: true);
            // The hold preserves the original show identity; do not invent historical Catalog snapshots.
            migrationBuilder.Sql("""
                UPDATE orders AS o SET "ShowId" = h."ShowId"
                FROM holds AS h WHERE o."HoldId" = h."Id" AND o."ShowId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EventId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShowEndAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShowId",
                table: "orders");
        }
    }
}
