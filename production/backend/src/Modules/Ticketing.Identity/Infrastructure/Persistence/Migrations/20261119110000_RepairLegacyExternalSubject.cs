using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// Replaces placeholder subjects that are still the user's own email.
///
/// Two producers created that value:
///   * <c>AddCutoverState</c> backfilled external_subject = email where it was NULL/empty.
///   * Bug F2: the auth cookie carried external_subject = email, the OpenIddict authorize
///     endpoint preferred that claim over <c>sub</c>, and the BFF token exchange wrote the
///     email back into users.external_subject. See docs/identity-merge/R.md (F2) and
///     A6.md section 5.6, which measured 6 of 12 dev rows in that shape.
///
/// Such a row cannot match a login: provisioning matches by external_subject or id, so the
/// login misses it, inserts a new row, and collides with users_normalized_email_uq. The
/// canonical value for a locally created user is its id (AccountController,
/// BootstrapAdminService), which is also what ADR-011 requires.
///
/// The one legitimate case for external_subject = email is an IdP that really issues the
/// email as its <c>sub</c>. legacy_keycloak_subject records the subject the IdP issued, so
/// rows where the two agree are skipped. Rows without a recorded subject are local
/// accounts and are repaired.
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
              AND (
                  u.legacy_keycloak_subject IS NULL
                  OR lower(u.legacy_keycloak_subject) <> lower(u.external_subject)
              )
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