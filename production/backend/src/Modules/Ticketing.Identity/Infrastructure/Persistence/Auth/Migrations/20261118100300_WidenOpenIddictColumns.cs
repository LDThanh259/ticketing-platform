using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Auth.Migrations;

/// <summary>
/// Nới các cột varchar(50) của bảng OpenIddict trong schema `auth` sang text.
///
/// Model OpenIddict hiện tại ghi các giá trị dài hơn 50 ký tự (Type/Status/ReferenceId...)
/// nên insert authorization/token bị 22001. Các bảng trước đây do DDL consolidated tạo với
/// varchar(50); nới rộng ở đây để cả DB cũ (đã move sang auth) và DB mới đều chạy được.
/// </summary>
[DbContext(typeof(AuthDbContext))]
[Migration("20261118100300_WidenOpenIddictColumns")]
public partial class WidenOpenIddictColumns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE auth.openiddict_applications ALTER COLUMN "ApplicationType" TYPE text;
            ALTER TABLE auth.openiddict_applications ALTER COLUMN "ClientId" TYPE text;
            ALTER TABLE auth.openiddict_applications ALTER COLUMN "ClientType" TYPE text;
            ALTER TABLE auth.openiddict_applications ALTER COLUMN "ConcurrencyToken" TYPE text;
            ALTER TABLE auth.openiddict_applications ALTER COLUMN "ConsentType" TYPE text;

            ALTER TABLE auth.openiddict_authorizations ALTER COLUMN "ConcurrencyToken" TYPE text;
            ALTER TABLE auth.openiddict_authorizations ALTER COLUMN "Status" TYPE text;
            ALTER TABLE auth.openiddict_authorizations ALTER COLUMN "Subject" TYPE text;
            ALTER TABLE auth.openiddict_authorizations ALTER COLUMN "Type" TYPE text;

            ALTER TABLE auth.openiddict_scopes ALTER COLUMN "ConcurrencyToken" TYPE text;
            ALTER TABLE auth.openiddict_scopes ALTER COLUMN "Name" TYPE text;

            ALTER TABLE auth.openiddict_tokens ALTER COLUMN "ConcurrencyToken" TYPE text;
            ALTER TABLE auth.openiddict_tokens ALTER COLUMN "ReferenceId" TYPE text;
            ALTER TABLE auth.openiddict_tokens ALTER COLUMN "Status" TYPE text;
            ALTER TABLE auth.openiddict_tokens ALTER COLUMN "Subject" TYPE text;
            ALTER TABLE auth.openiddict_tokens ALTER COLUMN "Type" TYPE text;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Không thu hẹp lại: dữ liệu đã ghi có thể dài hơn varchar(50).
        migrationBuilder.Sql("SELECT 1;");
    }
}