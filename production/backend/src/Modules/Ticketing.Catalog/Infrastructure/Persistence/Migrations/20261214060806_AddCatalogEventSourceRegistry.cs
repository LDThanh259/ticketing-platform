using Microsoft.EntityFrameworkCore.Migrations;

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

public partial class AddCatalogEventSourceRegistry : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS ticketbox_import_sources (
                provider text NOT NULL, source_id text NOT NULL, event_id uuid NOT NULL UNIQUE,
                dataset_id text NOT NULL, payload_sha256 text NOT NULL, source_payload jsonb NOT NULL,
                resolved_payload jsonb NOT NULL, imported_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY(provider,source_id),
                FOREIGN KEY(event_id) REFERENCES events("Id") ON DELETE RESTRICT
            );
            ALTER TABLE ticketbox_import_sources
                ADD COLUMN organization_id uuid,
                ADD COLUMN source_url varchar(2048),
                ADD COLUMN entity_manifest jsonb NOT NULL DEFAULT '{}',
                ADD COLUMN status varchar(16) NOT NULL DEFAULT 'unverified',
                ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now(),
                ADD COLUMN completed_at timestamptz,
                ADD COLUMN imported_by uuid,
                ADD CONSTRAINT "CK_ticketbox_import_sources_status"
                    CHECK (status IN ('unverified','partial','complete'));
            UPDATE ticketbox_import_sources s
            SET organization_id = e."OrganizationId", updated_at = s.imported_at
            FROM events e WHERE e."Id" = s.event_id;
            ALTER TABLE ticketbox_import_sources ALTER COLUMN organization_id SET NOT NULL;
            CREATE INDEX "IX_ticketbox_import_sources_organization_id_source_id"
                ON ticketbox_import_sources(organization_id, source_id);

            -- Older SQL generators omit organization_id. Resolve it from the parent for those inserts.
            CREATE FUNCTION ticketbox_source_scope() RETURNS trigger LANGUAGE plpgsql SET search_path FROM CURRENT AS $$
            BEGIN
                IF NEW.organization_id IS NULL THEN
                    SELECT "OrganizationId" INTO NEW.organization_id FROM events WHERE "Id" = NEW.event_id;
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER ticketbox_source_scope BEFORE INSERT ON ticketbox_import_sources
                FOR EACH ROW EXECUTE FUNCTION ticketbox_source_scope();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE ticketbox_import_sources IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT FROM ticketbox_import_sources WHERE status <> 'unverified') THEN
                    RAISE EXCEPTION 'Rollback would discard API import checkpoints';
                END IF;
            END $$;
            DROP TRIGGER ticketbox_source_scope ON ticketbox_import_sources;
            DROP FUNCTION ticketbox_source_scope();
            ALTER TABLE ticketbox_import_sources DROP COLUMN organization_id, DROP COLUMN source_url,
                DROP COLUMN entity_manifest, DROP COLUMN status, DROP COLUMN updated_at,
                DROP COLUMN completed_at, DROP COLUMN imported_by;
            """);
    }
}
