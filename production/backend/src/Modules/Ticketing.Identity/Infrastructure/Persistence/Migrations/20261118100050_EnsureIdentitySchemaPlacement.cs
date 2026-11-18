using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Đảm bảo các bảng identity nằm đúng schema `identity`.
///
/// Migration `20260816055612_AddIdentityRbacSchema` được scaffold khi model chưa khai báo
/// default schema, nên trên database trắng EF tạo các bảng ở `public`. DDL consolidated
/// trước đây che mất lỗi này (nó tự tạo schema identity). Migration này chuyển các bảng
/// còn nằm ở `public` sang `identity`, GIỮ NGUYÊN dữ liệu và tên index/constraint.
///
/// Chạy trước 20261118100100_AddAspNetIdentityColumns nhờ id nhỏ hơn.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261118100050_EnsureIdentitySchemaPlacement")]
public partial class EnsureIdentitySchemaPlacement : Migration
{
    private const string Tables = "users, roles, user_roles, user_permissions, role_permissions, permissions, organizations, organization_members, audit_logs, sessions, outbox_events, user_claims, user_logins, user_tokens";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($"""
            CREATE SCHEMA IF NOT EXISTS identity;

            DO $$
            DECLARE
                t text;
                moved integer := 0;
            BEGIN
                FOREACH t IN ARRAY ARRAY['{Tables.Replace(", ", "','")}'] LOOP
                    IF to_regclass('identity.' || t) IS NULL AND to_regclass('public.' || t) IS NOT NULL THEN
                        EXECUTE format('ALTER TABLE public.%I SET SCHEMA identity', t);
                        moved := moved + 1;
                    END IF;
                END LOOP;
                RAISE NOTICE 'Moved % table(s) from public to identity.', moved;
            END $$;

            -- identity.users có external_subject NOT NULL (model RBAC), nhưng ASP.NET
            -- Identity (UserManager.CreateAsync) insert không set cột này. Đặt default để
            -- hai writer dùng chung bảng; RBAC upsert sau đó ghi đè bằng subject thật.
            ALTER TABLE identity.users ALTER COLUMN external_subject SET DEFAULT (gen_random_uuid())::text;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Không chuyển ngược: schema identity là chủ sở hữu theo thiết kế mới.
        migrationBuilder.Sql("SELECT 1;");
    }
}