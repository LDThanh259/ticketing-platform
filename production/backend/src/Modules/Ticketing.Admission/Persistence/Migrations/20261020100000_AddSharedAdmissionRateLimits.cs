using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Admission.Persistence.Migrations;

[DbContext(typeof(AdmissionDbContext))]
[Migration("20261020100000_AddSharedAdmissionRateLimits")]
public partial class AddSharedAdmissionRateLimits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "admission_rate_limit_counters" (
                "Policy" text NOT NULL,
                "Scope" text NOT NULL,
                "KeyHash" text NOT NULL,
                "WindowStartUnixMilliseconds" bigint NOT NULL,
                "Count" integer NOT NULL,
                CONSTRAINT "PK_admission_rate_limit_counters"
                    PRIMARY KEY ("Policy", "Scope", "KeyHash", "WindowStartUnixMilliseconds"),
                CONSTRAINT "CK_admission_rate_limit_counters_count" CHECK ("Count" > 0)
            );
            CREATE INDEX "IX_admission_rate_limit_counters_WindowStartUnixMilliseconds"
                ON "admission_rate_limit_counters" ("WindowStartUnixMilliseconds");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS \"admission_rate_limit_counters\";");
    }
}
