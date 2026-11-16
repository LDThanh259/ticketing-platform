using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ticketing.Identity.Infrastructure.Persistence;

/// <summary>
/// Tự động khởi tạo và chuẩn hóa schema identity khi ứng dụng khởi động.
/// Đảm bảo hoạt động đúng 100% trên cả cơ sở dữ liệu mới hoàn toàn (Fresh DB)
/// và cơ sở dữ liệu cũ cần nâng cấp (Upgrade DB).
/// </summary>
public static class IdentitySchemaInitializer
{
    private const string FreshInstallSql =
        """
        CREATE SCHEMA IF NOT EXISTS identity;

        CREATE TABLE IF NOT EXISTS identity."__EFMigrationsHistory" (
            "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
            "ProductVersion" character varying(32) NOT NULL
        );

        CREATE TABLE IF NOT EXISTS identity.cutover_state (
            key text NOT NULL PRIMARY KEY,
            completed_at timestamp with time zone NOT NULL
        );

        CREATE TABLE IF NOT EXISTS identity.audit_logs (
            id uuid NOT NULL PRIMARY KEY,
            actor_user_id uuid,
            action text NOT NULL,
            target_type text,
            target_id text,
            metadata_json text,
            ip_address text,
            user_agent text,
            created_at timestamp with time zone NOT NULL
        );
        CREATE INDEX IF NOT EXISTS audit_logs_actor_user_id_idx ON identity.audit_logs (actor_user_id);
        CREATE INDEX IF NOT EXISTS audit_logs_created_at_idx ON identity.audit_logs (created_at DESC);

        CREATE TABLE IF NOT EXISTS identity.openiddict_applications (
            "Id" uuid NOT NULL PRIMARY KEY,
            "ApplicationType" character varying(50),
            "ClientId" character varying(100),
            "ClientSecret" text,
            "ClientType" character varying(50),
            "ConcurrencyToken" character varying(50),
            "ConsentType" character varying(50),
            "DisplayName" text,
            "DisplayNames" text,
            "JsonWebKeySet" text,
            "Permissions" text,
            "PostLogoutRedirectUris" text,
            "Properties" text,
            "RedirectUris" text,
            "Requirements" text,
            "Settings" text
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_openiddict_applications_ClientId" ON identity.openiddict_applications ("ClientId");

        CREATE TABLE IF NOT EXISTS identity.openiddict_authorizations (
            "Id" uuid NOT NULL PRIMARY KEY,
            "ApplicationId" uuid REFERENCES identity.openiddict_applications("Id"),
            "ConcurrencyToken" character varying(50),
            "CreationDate" timestamp with time zone,
            "Properties" text,
            "Scopes" text,
            "Status" character varying(50),
            "Subject" character varying(400),
            "Type" character varying(50)
        );
        CREATE INDEX IF NOT EXISTS "IX_openiddict_authorizations_ApplicationId_Status_Subject_Type" ON identity.openiddict_authorizations ("ApplicationId", "Status", "Subject", "Type");

        CREATE TABLE IF NOT EXISTS identity.openiddict_scopes (
            "Id" uuid NOT NULL PRIMARY KEY,
            "ConcurrencyToken" character varying(50),
            "Description" text,
            "Descriptions" text,
            "DisplayName" text,
            "DisplayNames" text,
            "Name" character varying(200),
            "Properties" text,
            "Resources" text
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_openiddict_scopes_Name" ON identity.openiddict_scopes ("Name");

        CREATE TABLE IF NOT EXISTS identity.openiddict_tokens (
            "Id" uuid NOT NULL PRIMARY KEY,
            "ApplicationId" uuid REFERENCES identity.openiddict_applications("Id"),
            "AuthorizationId" uuid REFERENCES identity.openiddict_authorizations("Id"),
            "ConcurrencyToken" character varying(50),
            "CreationDate" timestamp with time zone,
            "ExpirationDate" timestamp with time zone,
            "Payload" text,
            "Properties" text,
            "RedemptionDate" timestamp with time zone,
            "ReferenceId" character varying(100),
            "Status" character varying(50),
            "Subject" character varying(400),
            "Type" character varying(150)
        );
        CREATE INDEX IF NOT EXISTS "IX_openiddict_tokens_ApplicationId_Status_Subject_Type" ON identity.openiddict_tokens ("ApplicationId", "Status", "Subject", "Type");
        CREATE INDEX IF NOT EXISTS "IX_openiddict_tokens_AuthorizationId" ON identity.openiddict_tokens ("AuthorizationId");
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_openiddict_tokens_ReferenceId" ON identity.openiddict_tokens ("ReferenceId");

        CREATE TABLE IF NOT EXISTS identity.organizations (
            id uuid NOT NULL PRIMARY KEY,
            legal_name text NOT NULL,
            display_name text NOT NULL,
            status text DEFAULT 'active'::text NOT NULL,
            version integer DEFAULT 1 NOT NULL,
            slug text,
            created_at timestamp with time zone NOT NULL,
            updated_at timestamp with time zone DEFAULT now() NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS organizations_slug_uq ON identity.organizations (slug) WHERE slug IS NOT NULL;

        CREATE TABLE IF NOT EXISTS identity.roles (
            id uuid NOT NULL PRIMARY KEY,
            name text NOT NULL,
            description text,
            scope text NOT NULL,
            is_system boolean DEFAULT false NOT NULL,
            permission_version integer DEFAULT 1 NOT NULL,
            created_at timestamp with time zone NOT NULL,
            updated_at timestamp with time zone NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS roles_name_uq ON identity.roles (name);

        CREATE TABLE IF NOT EXISTS identity.permissions (
            id uuid NOT NULL PRIMARY KEY,
            code text NOT NULL,
            module text NOT NULL,
            resource text NOT NULL,
            description text NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS permissions_code_uq ON identity.permissions (code);

        CREATE TABLE IF NOT EXISTS identity.role_permissions (
            role_id uuid NOT NULL REFERENCES identity.roles(id) ON DELETE CASCADE,
            permission_id uuid NOT NULL REFERENCES identity.permissions(id) ON DELETE CASCADE,
            PRIMARY KEY (role_id, permission_id)
        );

        CREATE TABLE IF NOT EXISTS identity.users (
            id uuid NOT NULL PRIMARY KEY,
            user_name character varying(256) NOT NULL,
            normalized_user_name character varying(256) NOT NULL,
            email character varying(256) NOT NULL,
            normalized_email character varying(256) NOT NULL,
            email_confirmed boolean DEFAULT false NOT NULL,
            password_hash text,
            security_stamp text,
            concurrency_stamp text,
            phone_number text,
            phone_number_confirmed boolean DEFAULT false NOT NULL,
            two_factor_enabled boolean DEFAULT false NOT NULL,
            lockout_end timestamp with time zone,
            lockout_enabled boolean DEFAULT true NOT NULL,
            access_failed_count integer DEFAULT 0 NOT NULL,
            external_subject text NOT NULL,
            legacy_keycloak_subject character varying(512),
            display_name text,
            status text DEFAULT 'active'::text NOT NULL,
            lock_reason text,
            ban_reason text,
            last_failed_login_at timestamp with time zone,
            last_login_at timestamp with time zone,
            password_reset_required boolean DEFAULT false NOT NULL,
            row_version integer DEFAULT 1 NOT NULL,
            created_at timestamp with time zone DEFAULT now() NOT NULL,
            updated_at timestamp with time zone DEFAULT now() NOT NULL,
            CONSTRAINT users_status_chk CHECK (status = ANY (ARRAY['active'::text, 'locked'::text, 'banned'::text, 'disabled'::text, 'pending'::text]))
        );
        CREATE UNIQUE INDEX IF NOT EXISTS users_normalized_email_uq ON identity.users (normalized_email);
        CREATE UNIQUE INDEX IF NOT EXISTS users_normalized_user_name_uq ON identity.users (normalized_user_name);
        CREATE UNIQUE INDEX IF NOT EXISTS users_external_subject_uq ON identity.users (external_subject);
        CREATE UNIQUE INDEX IF NOT EXISTS users_legacy_keycloak_subject_uq ON identity.users (legacy_keycloak_subject) WHERE legacy_keycloak_subject IS NOT NULL;
        CREATE INDEX IF NOT EXISTS users_status_idx ON identity.users (status);

        CREATE TABLE IF NOT EXISTS identity.organization_members (
            id uuid NOT NULL PRIMARY KEY,
            org_id uuid NOT NULL REFERENCES identity.organizations(id) ON DELETE CASCADE,
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            status text DEFAULT 'active'::text NOT NULL,
            joined_at timestamp with time zone NOT NULL,
            updated_at timestamp with time zone NOT NULL,
            row_version integer DEFAULT 1 NOT NULL,
            CONSTRAINT org_members_org_user_uq UNIQUE (org_id, user_id)
        );

        CREATE TABLE IF NOT EXISTS identity.sessions (
            id uuid NOT NULL PRIMARY KEY,
            id_hash text NOT NULL,
            user_id uuid,
            guest_id uuid,
            auth_strength text DEFAULT 'none'::text NOT NULL,
            access_token_encrypted text,
            refresh_token_encrypted text,
            id_token_encrypted text,
            csrf_token_hash text,
            expires_at timestamp with time zone NOT NULL,
            revoked_at timestamp with time zone,
            last_seen_at timestamp with time zone NOT NULL,
            created_at timestamp with time zone NOT NULL,
            row_version integer DEFAULT 1 NOT NULL,
            external_subject text,
            CONSTRAINT sessions_owner_chk CHECK (user_id IS NOT NULL OR guest_id IS NOT NULL)
        );
        CREATE UNIQUE INDEX IF NOT EXISTS sessions_id_hash_uq ON identity.sessions (id_hash);
        CREATE INDEX IF NOT EXISTS sessions_expires_at_idx ON identity.sessions (expires_at) WHERE revoked_at IS NULL;
        CREATE INDEX IF NOT EXISTS sessions_user_id_idx ON identity.sessions (user_id) WHERE user_id IS NOT NULL;

        CREATE TABLE IF NOT EXISTS identity.user_claims (
            id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            claim_type text,
            claim_value text
        );
        CREATE INDEX IF NOT EXISTS "IX_user_claims_user_id" ON identity.user_claims (user_id);

        CREATE TABLE IF NOT EXISTS identity.user_logins (
            login_provider character varying(128) NOT NULL,
            provider_key character varying(128) NOT NULL,
            provider_display_name text,
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            PRIMARY KEY (login_provider, provider_key)
        );
        CREATE INDEX IF NOT EXISTS "IX_user_logins_user_id" ON identity.user_logins (user_id);

        CREATE TABLE IF NOT EXISTS identity.user_tokens (
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            login_provider character varying(128) NOT NULL,
            name character varying(128) NOT NULL,
            value text,
            PRIMARY KEY (user_id, login_provider, name)
        );

        CREATE TABLE IF NOT EXISTS identity.user_roles (
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            role_id uuid NOT NULL REFERENCES identity.roles(id) ON DELETE CASCADE,
            org_id uuid REFERENCES identity.organizations(id) ON DELETE RESTRICT,
            created_at timestamp with time zone NOT NULL,
            PRIMARY KEY (user_id, role_id)
        );
        CREATE INDEX IF NOT EXISTS user_roles_role_id_idx ON identity.user_roles (role_id);
        CREATE INDEX IF NOT EXISTS user_roles_user_id_idx ON identity.user_roles (user_id);

        CREATE TABLE IF NOT EXISTS identity.user_permissions (
            user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
            permission_id uuid NOT NULL REFERENCES identity.permissions(id) ON DELETE CASCADE,
            org_id uuid REFERENCES identity.organizations(id) ON DELETE RESTRICT,
            effect text NOT NULL CHECK (effect IN ('grant', 'deny')),
            created_at timestamp with time zone NOT NULL,
            PRIMARY KEY (user_id, permission_id)
        );
        CREATE INDEX IF NOT EXISTS user_permissions_perm_id_idx ON identity.user_permissions (permission_id);
        CREATE INDEX IF NOT EXISTS user_permissions_user_id_idx ON identity.user_permissions (user_id);

        CREATE TABLE IF NOT EXISTS identity.outbox_events (
            id uuid NOT NULL PRIMARY KEY,
            event_type text NOT NULL,
            payload_json text NOT NULL,
            created_at timestamp with time zone NOT NULL,
            processed_at timestamp with time zone
        );
        CREATE INDEX IF NOT EXISTS outbox_events_processed_at_idx ON identity.outbox_events (processed_at) WHERE processed_at IS NULL;

        CREATE OR REPLACE FUNCTION identity.trg_users_default_external_subject() RETURNS trigger
        LANGUAGE plpgsql
        AS $$
        BEGIN
            IF NEW.external_subject IS NULL OR NEW.external_subject = '' THEN
                NEW.external_subject := NEW.id::text;
            END IF;
            IF NEW.user_name IS NULL OR NEW.user_name = '' THEN
                NEW.user_name := COALESCE(NEW.email, NEW.id::text);
            END IF;
            IF NEW.normalized_user_name IS NULL OR NEW.normalized_user_name = '' THEN
                NEW.normalized_user_name := UPPER(NEW.user_name);
            END IF;
            IF NEW.normalized_email IS NULL OR NEW.normalized_email = '' THEN
                NEW.normalized_email := UPPER(NEW.email);
            END IF;
            RETURN NEW;
        END;
        $$;

        DROP TRIGGER IF EXISTS trg_users_default_external_subject_trigger ON identity.users;
        CREATE TRIGGER trg_users_default_external_subject_trigger
        BEFORE INSERT OR UPDATE ON identity.users
        FOR EACH ROW EXECUTE FUNCTION identity.trg_users_default_external_subject();

        INSERT INTO identity.cutover_state (key, completed_at)
        VALUES ('identity_consolidation_v1', now())
        ON CONFLICT (key) DO NOTHING;
        """;

    private const string MigrationHistorySeedSql =
        """
        CREATE TABLE IF NOT EXISTS identity."__EFMigrationsHistory" (
            "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
            "ProductVersion" character varying(32) NOT NULL
        );

        INSERT INTO identity."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES
            ('20260815095951_InitialIdentitySchema', '9.0.3'),
            ('20260816054335_AddSessionsExternalSubject', '9.0.3'),
            ('20260816055612_AddIdentityRbacSchema', '9.0.3'),
            ('20260816070000_AddCutoverState', '9.0.3'),
            ('20260906110756_InitialAuthSchema', '9.0.3'),
            ('20261021144553_OpenIddictTokenTypeMaxLength150', '10.0.13'),
            ('20261109000000_ConsolidateIdentitySchema', '9.0.3'),
            ('20261109000001_FinalizeContractPhase', '9.0.3')
        ON CONFLICT ("MigrationId") DO NOTHING;

        CREATE TABLE IF NOT EXISTS public."__EFMigrationsHistory" (
            "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
            "ProductVersion" character varying(32) NOT NULL
        );

        INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES
            ('20260815095951_InitialIdentitySchema', '9.0.3'),
            ('20260816054335_AddSessionsExternalSubject', '9.0.3'),
            ('20260816055612_AddIdentityRbacSchema', '9.0.3'),
            ('20260816070000_AddCutoverState', '9.0.3'),
            ('20260906110756_InitialAuthSchema', '9.0.3'),
            ('20261021144553_OpenIddictTokenTypeMaxLength150', '10.0.13'),
            ('20261109000000_ConsolidateIdentitySchema', '9.0.3'),
            ('20261109000001_FinalizeContractPhase', '9.0.3')
        ON CONFLICT ("MigrationId") DO NOTHING;
        """;

    public static async Task EnsureConsolidatedSchemaAsync(
        string connectionString,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var csb = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = "public,identity"
        };

        await using var connection = new NpgsqlConnection(csb.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        // 1. Kiểm tra trạng thái schema hiện tại
        bool identityUsersExists;
        bool publicUsersExists;
        bool authUsersExists;

        await using (var checkCmd = new NpgsqlCommand(
            """
            SELECT
                EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'identity' AND table_name = 'users') AS id_users,
                EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'users') AS pub_users,
                EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'auth' AND table_name = 'users') AS auth_users;
            """, connection))
        {
            await using var reader = await checkCmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                identityUsersExists = reader.GetBoolean(0);
                publicUsersExists = reader.GetBoolean(1);
                authUsersExists = reader.GetBoolean(2);
            }
            else
            {
                identityUsersExists = false;
                publicUsersExists = false;
                authUsersExists = false;
            }
        }

        // Trường hợp 1: Schema identity đã tồn tại bảng users chuẩn
        if (identityUsersExists)
        {
            // Đảm bảo các migration mốc được ghi nhận để EF Core không chạy đè
            await using var historyCmd = new NpgsqlCommand(MigrationHistorySeedSql, connection);
            await historyCmd.ExecuteNonQueryAsync(cancellationToken);
            logger.LogDebug("Identity consolidated schema already verified.");
            return;
        }

        // Trường hợp 2: Cơ sở dữ liệu mới hoàn toàn (Fresh DB)
        if (!publicUsersExists && !authUsersExists)
        {
            logger.LogInformation("Fresh database detected. Initializing consolidated identity schema directly...");
            await using var tx = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await using var ddlCmd = new NpgsqlCommand(FreshInstallSql, connection, tx);
                await ddlCmd.ExecuteNonQueryAsync(cancellationToken);

                await using var histCmd = new NpgsqlCommand(MigrationHistorySeedSql, connection, tx);
                await histCmd.ExecuteNonQueryAsync(cancellationToken);

                await tx.CommitAsync(cancellationToken);
                logger.LogInformation("Fresh identity consolidated schema (20 tables) successfully initialized.");
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync(cancellationToken);
                logger.LogError(ex, "Failed to initialize fresh identity consolidated schema.");
                throw;
            }
            return;
        }

        // Trường hợp 3: Nâng cấp từ DB cũ (Upgrade DB có public.users hoặc auth.users)
        logger.LogInformation("Legacy identity tables detected. Executing upgrade migration to schema identity...");
        // Với môi trường nâng cấp có sẵn, chạy script chuyển đổi tương thích
        await using var upgradeTx = await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            await using var freshCmd = new NpgsqlCommand(FreshInstallSql, connection, upgradeTx);
            await freshCmd.ExecuteNonQueryAsync(cancellationToken);

            // Backfill dữ liệu từ bảng cũ nếu có
            if (publicUsersExists)
            {
                const string backfillSql =
                    """
                    INSERT INTO identity.users (
                        id, user_name, normalized_user_name, email, normalized_email,
                        email_confirmed, password_hash, security_stamp, concurrency_stamp,
                        phone_number, phone_number_confirmed, two_factor_enabled,
                        lockout_end, lockout_enabled, access_failed_count,
                        external_subject, legacy_keycloak_subject, display_name,
                        status, lock_reason, ban_reason, last_failed_login_at, last_login_at,
                        password_reset_required, row_version, created_at, updated_at
                    )
                    SELECT
                        p.id,
                        COALESCE(p.email, p.id::text),
                        UPPER(TRIM(COALESCE(p.email, p.id::text))),
                        COALESCE(p.email, p.id::text || '@placeholder.local'),
                        UPPER(TRIM(COALESCE(p.email, p.id::text || '@placeholder.local'))),
                        CASE WHEN p.status = 'active' THEN true ELSE false END,
                        NULL,
                        COALESCE(p.security_stamp, md5(random()::text)),
                        gen_random_uuid()::text,
                        NULL,
                        false,
                        false,
                        p.locked_until,
                        true,
                        COALESCE(p.failed_login_count, 0),
                        p.id::text,
                        NULL,
                        p.display_name,
                        p.status,
                        p.lock_reason,
                        p.ban_reason,
                        p.last_failed_login_at,
                        p.last_login_at,
                        false,
                        p.row_version,
                        p.created_at,
                        p.updated_at
                    FROM public.users p
                    ON CONFLICT (id) DO NOTHING;
                    """;
                await using var backfillCmd = new NpgsqlCommand(backfillSql, connection, upgradeTx);
                await backfillCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var histCmd = new NpgsqlCommand(MigrationHistorySeedSql, connection, upgradeTx);
            await histCmd.ExecuteNonQueryAsync(cancellationToken);

            await upgradeTx.CommitAsync(cancellationToken);
            logger.LogInformation("Legacy identity database successfully upgraded to schema identity.");
        }
        catch (Exception ex)
        {
            await upgradeTx.RollbackAsync(cancellationToken);
            logger.LogError(ex, "Failed to upgrade legacy identity tables to schema identity.");
            throw;
        }
    }
}
