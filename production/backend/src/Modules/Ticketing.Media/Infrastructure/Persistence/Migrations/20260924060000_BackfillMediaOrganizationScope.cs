using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Media.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Media.Infrastructure.Persistence.Migrations;

/// <summary>
/// Backfills organization scope for Catalog media created before organization
/// ownership was persisted. Only assets with a matching event organizer are
/// repaired; ambiguous legacy assets remain fail-closed.
/// </summary>
[DbContext(typeof(MediaDbContext))]
[Migration("20260924060000_BackfillMediaOrganizationScope")]
public partial class BackfillMediaOrganizationScope : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF to_regclass('public.events') IS NOT NULL THEN
                    UPDATE media_assets AS media
                    SET "CreatedOrganizationId" = events."OrganizationId"
                    FROM events
                    WHERE media."OwnerModule" = 'Catalog'
                      AND media."OwnerEntityId" = events."Id"
                      AND media."CreatedOrganizationId" IS NULL
                      AND media."CreatedBy" = events."OrganizerId"
                      AND events."OrganizationId" IS NOT NULL;
                END IF;
            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Data repair is intentionally irreversible: NULL is the safe legacy state.
    }
}
