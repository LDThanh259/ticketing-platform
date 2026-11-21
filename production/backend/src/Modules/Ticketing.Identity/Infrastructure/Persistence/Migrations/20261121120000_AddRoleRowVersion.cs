using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Migrations;

[DbContext(typeof(IdentityDbContext))]
[Migration("20261121120000_AddRoleRowVersion")]
public sealed class AddRoleRowVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE identity.roles ADD COLUMN IF NOT EXISTS row_version integer NOT NULL DEFAULT 1;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE identity.roles DROP COLUMN IF EXISTS row_version;");
    }
}
