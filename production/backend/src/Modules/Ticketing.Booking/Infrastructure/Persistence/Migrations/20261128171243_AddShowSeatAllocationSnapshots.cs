using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShowSeatAllocationSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "MapVersionId",
                table: "order_item_seat_allocations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReleasedAt",
                table: "order_item_seat_allocations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ShowId",
                table: "order_item_seat_allocations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("""
                UPDATE "order_item_seat_allocations" a
                SET "ShowId" = h."ShowId"
                FROM "order_items" oi
                JOIN "orders" o ON o."Id" = oi."OrderId"
                JOIN "holds" h ON h."Id" = o."HoldId"
                WHERE oi."Id" = a."OrderItemId";

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "order_item_seat_allocations" WHERE "ShowId" = '00000000-0000-0000-0000-000000000000') THEN
                        RAISE EXCEPTION 'Cannot backfill seat allocation ShowId from orders.';
                    END IF;
                END $$;

                DO $integrity$
                BEGIN
                    IF to_regclass('inventory_units') IS NOT NULL THEN
                        IF EXISTS (
                            SELECT 1 FROM "order_item_seat_allocations" a
                            LEFT JOIN "inventory_units" u ON u."Id" = a."InventoryUnitId"
                            JOIN "order_items" i ON i."Id" = a."OrderItemId"
                            WHERE u."Id" IS NULL OR u."ShowId" <> a."ShowId" OR u."TicketTypeId" <> i."TicketTypeId"
                        ) THEN
                            RAISE EXCEPTION 'Seat allocation preflight: missing inventory or mismatched show/ticket type.';
                        END IF;
                        UPDATE "order_item_seat_allocations" a SET "ReleasedAt" = now()
                        FROM "order_items" i JOIN "orders" o ON o."Id" = i."OrderId"
                        JOIN "holds" h ON h."Id" = o."HoldId", "inventory_units" u
                        WHERE i."Id" = a."OrderItemId" AND u."Id" = a."InventoryUnitId"
                          AND o."Status" = 'Expired' AND h."ExpiresAt" <= now()
                          AND (u."Status" = 'Available'
                              OR (u."Status" = 'Held' AND u."ActiveHoldId" IS DISTINCT FROM h."Id")
                              OR (u."Status" = 'Held' AND u."ActiveHoldId" = h."Id" AND u."HoldExpiresAt" <= now()));
                    ELSIF EXISTS (SELECT 1 FROM "order_item_seat_allocations") THEN
                        RAISE EXCEPTION 'Seat allocation preflight: inventory is unavailable for auditing existing snapshots.';
                    END IF;
                    IF to_regclass('tickets') IS NOT NULL THEN
                        IF EXISTS (
                            SELECT 1 FROM "order_item_seat_allocations" a JOIN "tickets" t
                                ON t."OrderItemId" = a."OrderItemId" AND t."Ordinal" = a."TicketOrdinal"
                            WHERE t."ShowId" IS DISTINCT FROM a."ShowId"
                                OR t."InventoryUnitId" IS DISTINCT FROM a."InventoryUnitId"
                                OR t."SeatLabel" IS DISTINCT FROM a."SeatLabel"
                                OR t."SectionId" IS DISTINCT FROM a."SectionId"
                        ) THEN
                            RAISE EXCEPTION 'Seat allocation preflight: historical ticket snapshot differs from its allocation; no ticket will be rewritten.';
                        END IF;
                    END IF;
                END $integrity$;

                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM "order_item_seat_allocations" a
                        WHERE a."ReleasedAt" IS NULL
                        GROUP BY a."ShowId", a."InventoryUnitId"
                        HAVING count(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'Cannot add active show-seat unique index: duplicate active allocations exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.CreateIndex(
                name: "ux_order_item_seat_allocations_active_show_seat",
                table: "order_item_seat_allocations",
                columns: new[] { "ShowId", "InventoryUnitId" },
                unique: true,
                filter: "\"ReleasedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "order_item_seat_allocations" WHERE "MapVersionId" IS NULL) THEN
                        RAISE EXCEPTION 'Cannot restore required legacy MapVersionId after show-map allocations were written. Roll forward or restore a pre-upgrade backup; binary rollback requires verified data compatibility.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(
                name: "ux_order_item_seat_allocations_active_show_seat",
                table: "order_item_seat_allocations");

            migrationBuilder.DropColumn(
                name: "ReleasedAt",
                table: "order_item_seat_allocations");

            migrationBuilder.DropColumn(
                name: "ShowId",
                table: "order_item_seat_allocations");

            migrationBuilder.AlterColumn<Guid>(
                name: "MapVersionId",
                table: "order_item_seat_allocations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
