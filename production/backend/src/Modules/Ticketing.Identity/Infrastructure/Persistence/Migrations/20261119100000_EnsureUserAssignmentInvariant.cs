using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Reasserts the assignment timestamp invariant for databases that already recorded
/// AlignUserAssignmentColumns before its fresh-schema backfill was corrected.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261119100000_EnsureUserAssignmentInvariant")]
public partial class EnsureUserAssignmentInvariant : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE identity.user_permissions
            SET assigned_at = now()
            WHERE assigned_at IS NULL;

            UPDATE identity.user_roles
            SET assigned_at = now()
            WHERE assigned_at IS NULL;

            ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at SET DEFAULT now();
            ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at SET NOT NULL;

            ALTER TABLE identity.user_roles ALTER COLUMN assigned_at SET DEFAULT now();
            ALTER TABLE identity.user_roles ALTER COLUMN assigned_at SET NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // AlignUserAssignmentColumns already established the same invariant.
    }
}
