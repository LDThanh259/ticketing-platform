using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations;

[DbContext(typeof(BookingDbContext))]
[Migration("20261010121000_AddHoldActorShowIndex")]
public partial class AddHoldActorShowIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_holds_ActorId_ShowId\";",
            suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE INDEX CONCURRENTLY "IX_holds_ActorId_ShowId"
            ON "holds" ("ActorId", "ShowId");
            """, suppressTransaction: true);
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_holds_ActorId_ShowId_ExpiresAt\";",
            suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE INDEX CONCURRENTLY "IX_holds_ActorId_ShowId_ExpiresAt"
            ON "holds" ("ActorId", "ShowId", "ExpiresAt")
            WHERE "Status" = 'Active';
            """, suppressTransaction: true);
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_booking_idempotency_records_ExpiresAt\";",
            suppressTransaction: true);
        migrationBuilder.Sql("""
            CREATE INDEX CONCURRENTLY "IX_booking_idempotency_records_ExpiresAt"
            ON "booking_idempotency_records" ("ExpiresAt");
            """, suppressTransaction: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_booking_idempotency_records_ExpiresAt\";",
            suppressTransaction: true);
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_holds_ActorId_ShowId_ExpiresAt\";",
            suppressTransaction: true);
        migrationBuilder.Sql("DROP INDEX CONCURRENTLY IF EXISTS \"IX_holds_ActorId_ShowId\";",
            suppressTransaction: true);
    }
}
