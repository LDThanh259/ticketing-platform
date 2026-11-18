using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Bổ sung các cột ASP.NET Identity mà AuthDbContext dùng trên bảng dùng chung
/// `identity.users` (trước đây do DDL consolidated tạo, không có trong migration).
///
/// Mọi câu lệnh đều IF NOT EXISTS nên chạy được trên:
///   - DB trắng (migration AddIdentityRbacSchema vừa tạo `users`),
///   - DB consolidated/legacy đã có sẵn các cột này (no-op).
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261118100100_AddAspNetIdentityColumns")]
public partial class AddAspNetIdentityColumns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS user_name character varying(256);
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS normalized_user_name character varying(256);
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS email character varying(256);
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS normalized_email character varying(256);
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS email_confirmed boolean NOT NULL DEFAULT false;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS password_hash text;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS security_stamp text;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS concurrency_stamp text;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS phone_number text;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS phone_number_confirmed boolean NOT NULL DEFAULT false;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS two_factor_enabled boolean NOT NULL DEFAULT false;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS lockout_end timestamp with time zone;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS lockout_enabled boolean NOT NULL DEFAULT true;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS access_failed_count integer NOT NULL DEFAULT 0;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS legacy_keycloak_subject character varying(512);
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS password_reset_required boolean NOT NULL DEFAULT false;
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS created_at timestamp with time zone NOT NULL DEFAULT now();
            ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS updated_at timestamp with time zone NOT NULL DEFAULT now();

            UPDATE identity.users SET user_name = COALESCE(NULLIF(user_name, ''), split_part(email, '@', 1))
                WHERE user_name IS NULL OR user_name = '';
            UPDATE identity.users SET normalized_user_name = UPPER(COALESCE(NULLIF(normalized_user_name, ''), split_part(email, '@', 1)))
                WHERE normalized_user_name IS NULL OR normalized_user_name = '';
            UPDATE identity.users SET email = split_part(COALESCE(user_name, external_subject, ''), '@', 1) || '@example.invalid'
                WHERE email IS NULL;
            UPDATE identity.users SET normalized_email = UPPER(email) WHERE normalized_email IS NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS auth_users_normalized_email_uq
                ON identity.users (normalized_email) WHERE normalized_email IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS auth_users_legacy_keycloak_subject_uq
                ON identity.users (legacy_keycloak_subject) WHERE legacy_keycloak_subject IS NOT NULL;
            """);

        // Các bảng RBAC cũng có thể thiếu cột audit so với model hiện tại (DB consolidated cũ).
        migrationBuilder.Sql("""
            ALTER TABLE identity.user_roles ADD COLUMN IF NOT EXISTS row_version integer NOT NULL DEFAULT 1;
            ALTER TABLE identity.user_permissions ADD COLUMN IF NOT EXISTS row_version integer NOT NULL DEFAULT 1;
            ALTER TABLE identity.user_permissions ADD COLUMN IF NOT EXISTS id uuid;
            UPDATE identity.user_permissions SET id = gen_random_uuid() WHERE id IS NULL;
            ALTER TABLE identity.user_permissions ALTER COLUMN id SET NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS user_permissions_pk_uq ON identity.user_permissions (id);
            ALTER TABLE identity.role_permissions ADD COLUMN IF NOT EXISTS created_at timestamp with time zone NOT NULL DEFAULT now();
            ALTER TABLE identity.role_permissions ADD COLUMN IF NOT EXISTS updated_at timestamp with time zone NOT NULL DEFAULT now();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Không drop: dữ liệu ASP.NET Identity (password_hash, email...) là dữ liệu thật.
        // Rollback chỉ có ý nghĩa khi schema được tạo mới hoàn toàn.
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS identity.auth_users_legacy_keycloak_subject_uq;
            DROP INDEX IF EXISTS identity.auth_users_normalized_email_uq;
            """);
    }
}