using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations;

[DbContext(typeof(BookingDbContext))]
[Migration("20261010122000_AddSharedBookingRateLimits")]
public partial class AddSharedBookingRateLimits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "booking_rate_limit_counters" (
                "Policy" text NOT NULL,
                "Scope" text NOT NULL,
                "KeyHash" text NOT NULL,
                "WindowStartUnixMilliseconds" bigint NOT NULL,
                "Count" integer NOT NULL,
                CONSTRAINT "PK_booking_rate_limit_counters"
                    PRIMARY KEY ("Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds"),
                CONSTRAINT "CK_booking_rate_limit_counters_count" CHECK ("Count" > 0)
            );
            CREATE INDEX "IX_booking_rate_limit_counters_WindowStartUnixMilliseconds"
                ON "booking_rate_limit_counters" ("WindowStartUnixMilliseconds");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS \"booking_rate_limit_counters\";");
    }
}
