using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Bổ sung invariant `assigned_at NOT NULL DEFAULT now()` cho user_roles / user_permissions.
///
/// DDL consolidated tạo 2 cột này nullable, nhưng reader của
/// PostgresUserPermissionService / UserRoleService đọc bằng GetDateTime (không nullable)
/// -> mọi dòng thiếu assigned_at làm /api/v1/session trả 500.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261118100500_AlignUserAssignmentColumns")]
public partial class AlignUserAssignmentColumns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE identity.user_permissions p
            SET assigned_at = COALESCE(p.assigned_at, p.created_at, now())
            WHERE p.assigned_at IS NULL;

            UPDATE identity.user_roles r
            SET assigned_at = COALESCE(r.assigned_at, r.assigned_at, now())
            WHERE r.assigned_at IS NULL;

            ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at SET DEFAULT now();
            ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at SET NOT NULL;

            ALTER TABLE identity.user_roles ALTER COLUMN assigned_at SET DEFAULT now();
            ALTER TABLE identity.user_roles ALTER COLUMN assigned_at SET NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE identity.user_roles ALTER COLUMN assigned_at DROP NOT NULL;
            ALTER TABLE identity.user_permissions ALTER COLUMN assigned_at DROP NOT NULL;
            """);
    }
}