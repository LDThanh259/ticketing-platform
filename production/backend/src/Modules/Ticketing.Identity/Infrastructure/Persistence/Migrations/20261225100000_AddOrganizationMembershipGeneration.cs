using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// M01 của nhân sự sự kiện. <c>membership_generation</c> phân biệt các lần tham gia tổ chức để phân
/// công sự kiện nội bộ của lần trước không tự có hiệu lực lại; <c>suspended_at</c> phục vụ đồng bộ
/// check-in offline. Dòng đang tạm ngưng được gán <c>suspended_at = updated_at</c>, mốc gần nhất
/// mà dữ liệu cũ còn giữ được.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261225100000_AddOrganizationMembershipGeneration")]
public sealed class AddOrganizationMembershipGeneration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE identity.organization_members
                ADD COLUMN IF NOT EXISTS membership_generation integer NOT NULL DEFAULT 1,
                ADD COLUMN IF NOT EXISTS suspended_at timestamp with time zone NULL;

            UPDATE identity.organization_members
            SET suspended_at = updated_at
            WHERE status = 'suspended' AND suspended_at IS NULL;

            ALTER TABLE identity.organization_members
                DROP CONSTRAINT IF EXISTS organization_members_generation_chk,
                ADD CONSTRAINT organization_members_generation_chk CHECK (membership_generation >= 1),
                DROP CONSTRAINT IF EXISTS organization_members_suspended_at_chk,
                ADD CONSTRAINT organization_members_suspended_at_chk CHECK ((status = 'suspended') = (suspended_at IS NOT NULL));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE identity.organization_members
                DROP CONSTRAINT IF EXISTS organization_members_suspended_at_chk,
                DROP CONSTRAINT IF EXISTS organization_members_generation_chk,
                DROP COLUMN IF EXISTS suspended_at,
                DROP COLUMN IF EXISTS membership_generation;
            """);
    }
}
