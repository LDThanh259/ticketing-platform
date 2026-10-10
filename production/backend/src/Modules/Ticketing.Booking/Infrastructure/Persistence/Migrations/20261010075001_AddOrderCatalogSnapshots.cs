using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderCatalogSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EventName",
                table: "orders",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ShowStartAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueAddress",
                table: "orders",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VenueName",
                table: "orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TicketTypeName",
                table: "order_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EventName",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ShowStartAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "VenueAddress",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "VenueName",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TicketTypeName",
                table: "order_items");
        }
    }
}
