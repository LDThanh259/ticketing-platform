using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Replaces placeholder subjects left by AddCutoverState, which backfilled
/// external_subject from email where it was NULL/empty.
/// A subject that is still the user's own email is not an IdP subject: provisioning
/// matches a login by external_subject (or by id), so such a row never matches a real
/// login, and re-provisioning the same email collides with users_normalized_email_uq.
/// The canonical value for a locally created user is its id (see AccountService and
/// BootstrapAdminService).
/// Giả định: subject của IdP là opaque (Keycloak-style UUID), đúng như các đường
/// provision/import hiện có. Nếu một IdP thật sự dùng email làm `sub`, hãy sửa subject
/// của hàng đó trước khi migration này chạy — không có cách nào phân biệt nó với
/// placeholder bằng dữ liệu.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261119110000_RepairLegacyExternalSubject")]
public partial class RepairLegacyExternalSubject : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE identity.users u
            SET external_subject = u.id::text,
                updated_at = now()
            WHERE u.external_subject IS NOT NULL
              AND lower(u.external_subject) = lower(u.email)
              AND u.external_subject <> u.id::text
              AND NOT EXISTS (
                  SELECT 1 FROM identity.users v
                  WHERE v.id <> u.id AND v.external_subject = u.id::text
              );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The previous value was the email itself, which may have changed since; writing
        // it back would recreate the invalid placeholder instead of the original subject.
    }
}