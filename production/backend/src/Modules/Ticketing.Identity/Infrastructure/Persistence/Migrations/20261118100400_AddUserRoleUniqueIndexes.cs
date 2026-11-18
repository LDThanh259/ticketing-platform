using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Tạo lại 2 unique index của `identity.user_roles` theo đúng model:
///   - user_roles_global_uq (user_id, role_id)       WHERE org_id IS NULL
///   - user_roles_org_uq    (user_id, role_id, org_id) WHERE org_id IS NOT NULL
///
/// DDL consolidated trước đây tạo bảng thiếu 2 index này, nên mọi câu lệnh
/// `ON CONFLICT DO NOTHING` (bootstrap admin, gán role customer, gán role tổ chức)
/// không có gì để conflict -> mỗi lần khởi động API lại chèn thêm một dòng `admin`.
///
/// Migration dedupe dữ liệu trùng trước khi tạo index để không fail trên DB đang chạy.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261118100400_AddUserRoleUniqueIndexes")]
public partial class AddUserRoleUniqueIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM identity.user_roles a
            USING identity.user_roles b
            WHERE a.ctid < b.ctid
              AND a.user_id = b.user_id
              AND a.role_id = b.role_id
              AND COALESCE(a.org_id, '00000000-0000-0000-0000-000000000000'::uuid)
                = COALESCE(b.org_id, '00000000-0000-0000-0000-000000000000'::uuid);

            CREATE UNIQUE INDEX IF NOT EXISTS user_roles_global_uq
                ON identity.user_roles (user_id, role_id) WHERE org_id IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS user_roles_org_uq
                ON identity.user_roles (user_id, role_id, org_id) WHERE org_id IS NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS identity.user_roles_org_uq;
            DROP INDEX IF EXISTS identity.user_roles_global_uq;
            """);
    }
}