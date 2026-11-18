using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Ticketing.Catalog.Infrastructure.Persistence;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

[Migration("20260920030000_AddOrganizationScope")]
[DbContext(typeof(CatalogDbContext))]
public partial class AddOrganizationScope : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "OrganizationId",
            table: "events",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OrganizationId",
            table: "venues",
            type: "uuid",
            nullable: true);

        // Backfill chỉ có nghĩa với DB đã có dữ liệu catalog cũ. Trên database trắng
        // (fresh install) migration Catalog chạy TRƯỚC khi schema identity tồn tại,
        // nên phải kiểm tra to_regclass trước khi tham chiếu identity.organization_members.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF to_regclass('identity.organization_members') IS NOT NULL THEN
                    UPDATE "events" e
                    SET "OrganizationId" = m.org_id
                    FROM identity.organization_members m
                    JOIN identity.organizations o ON o.id = m.org_id AND o.status = 'active'
                    WHERE e."OrganizationId" IS NULL AND m.user_id = e."OrganizerId" AND m.status = 'active';
                    UPDATE venues v
                    SET "OrganizationId" = m.org_id
                    FROM identity.organization_members m
                    JOIN identity.organizations o ON o.id = m.org_id AND o.status = 'active'
                    WHERE v."OrganizationId" IS NULL AND v."OrganizerId" = m.user_id AND m.status = 'active';
                END IF;
            END $$;
            INSERT INTO identity.organizations (id, legal_name, display_name, status, version, created_at, updated_at)
            SELECT '00000000-0000-0000-0000-000000000001', 'Legacy Catalog', 'Legacy Catalog', 'active', 1, now(), now()
            WHERE EXISTS (SELECT 1 FROM events WHERE "OrganizationId" IS NULL)
               OR EXISTS (SELECT 1 FROM venues WHERE "OrganizationId" IS NULL)
            ON CONFLICT (id) DO NOTHING;
            UPDATE "events" SET "OrganizationId" = '00000000-0000-0000-0000-000000000001' WHERE "OrganizationId" IS NULL;
            UPDATE venues SET "OrganizationId" = '00000000-0000-0000-0000-000000000001' WHERE "OrganizationId" IS NULL;
            """);

        migrationBuilder.AlterColumn<Guid>("OrganizationId", "events", type: "uuid", nullable: false, oldClrType: typeof(Guid?), oldType: "uuid", oldNullable: true);
        migrationBuilder.AlterColumn<Guid>("OrganizationId", "venues", type: "uuid", nullable: false, oldClrType: typeof(Guid?), oldType: "uuid", oldNullable: true);

        migrationBuilder.CreateIndex("IX_events_OrganizationId", "events", "OrganizationId");
        migrationBuilder.CreateIndex("IX_venues_OrganizationId", "venues", "OrganizationId");
        // FK trỏ sang identity.organizations (catalog ở schema public) — phải qualify
        // tường minh, vì migration chạy trên search_path mặc định.
        migrationBuilder.Sql("""
            ALTER TABLE events ADD CONSTRAINT "FK_events_organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES identity.organizations (id) ON DELETE RESTRICT;
            ALTER TABLE venues ADD CONSTRAINT "FK_venues_organizations_OrganizationId"
                FOREIGN KEY ("OrganizationId") REFERENCES identity.organizations (id) ON DELETE RESTRICT;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_events_OrganizationId", "events");
        migrationBuilder.DropIndex("IX_venues_OrganizationId", "venues");
        migrationBuilder.DropForeignKey("FK_events_organizations_OrganizationId", "events");
        migrationBuilder.DropForeignKey("FK_venues_organizations_OrganizationId", "venues");
        migrationBuilder.DropColumn("OrganizationId", "events");
        migrationBuilder.DropColumn("OrganizationId", "venues");
    }
}
