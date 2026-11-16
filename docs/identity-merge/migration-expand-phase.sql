-- ============================================================================
-- MASTER MIGRATION SCRIPT: EXPAND PHASE (SCHEMA IDENTITY CONSOLIDATION)
-- Database: ticketing_dev
-- Designed according to docs/identity-merge/A8.md (Section 5.4)
-- ============================================================================

\set ON_ERROR_STOP on
SET statement_timeout = '30s';
SET lock_timeout = '2s';

BEGIN TRANSACTION;

-- ----------------------------------------------------------------------------
-- BƯỚC 1: KHỞI TẠO SCHEMA IDENTITY VÀ CẤP QUYỀN
-- ----------------------------------------------------------------------------
CREATE SCHEMA IF NOT EXISTS identity;

-- ----------------------------------------------------------------------------
-- BƯỚC 2: CHUYỂN CÁC BẢNG OPENIDDICT VÀ USER AUTH SANG SCHEMA IDENTITY
-- ----------------------------------------------------------------------------
ALTER TABLE auth.openiddict_applications SET SCHEMA identity;
ALTER TABLE auth.openiddict_authorizations SET SCHEMA identity;
ALTER TABLE auth.openiddict_scopes SET SCHEMA identity;
ALTER TABLE auth.openiddict_tokens SET SCHEMA identity;
ALTER TABLE auth.user_claims SET SCHEMA identity;
ALTER TABLE auth.user_logins SET SCHEMA identity;
ALTER TABLE auth.user_tokens SET SCHEMA identity;

-- Xóa các bảng role không sử dụng của ASP.NET Identity (D6)
DROP TABLE IF EXISTS auth.user_roles CASCADE;
DROP TABLE IF EXISTS auth.role_claims CASCADE;
DROP TABLE IF EXISTS auth.roles CASCADE;

-- ----------------------------------------------------------------------------
-- BƯỚC 3: CHUYỂN CÁC BẢNG NGHIỆP VỤ TỪ PUBLIC SANG SCHEMA IDENTITY
-- ----------------------------------------------------------------------------
ALTER TABLE public.roles SET SCHEMA identity;
ALTER TABLE public.permissions SET SCHEMA identity;
ALTER TABLE public.role_permissions SET SCHEMA identity;
ALTER TABLE public.user_roles SET SCHEMA identity;
ALTER TABLE public.user_permissions SET SCHEMA identity;
ALTER TABLE public.organizations SET SCHEMA identity;
ALTER TABLE public.organization_members SET SCHEMA identity;
ALTER TABLE public.sessions SET SCHEMA identity;
ALTER TABLE public.audit_logs SET SCHEMA identity;
ALTER TABLE public.cutover_state SET SCHEMA identity;
ALTER TABLE public.outbox_events SET SCHEMA identity;

-- ----------------------------------------------------------------------------
-- BƯỚC 4: TẠO BẢNG IDENTITY.USERS (27 CỘT THỐNG NHẤT)
-- ----------------------------------------------------------------------------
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

-- ----------------------------------------------------------------------------
-- BƯỚC 5: BACKFILL DỮ LIỆU TỪ PUBLIC.USERS VÀ AUTH.USERS SANG IDENTITY.USERS
-- ----------------------------------------------------------------------------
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
    COALESCE(a.user_name, p.email),
    COALESCE(a.normalized_user_name, UPPER(TRIM(p.email))),
    COALESCE(a.email, p.email),
    COALESCE(a.normalized_email, UPPER(TRIM(p.email))),
    COALESCE(a.email_confirmed, CASE WHEN p.status = 'active' THEN true ELSE false END),
    a.password_hash,
    COALESCE(a.security_stamp, p.security_stamp),
    a.concurrency_stamp,
    a.phone_number,
    COALESCE(a.phone_number_confirmed, false),
    COALESCE(a.two_factor_enabled, false),
    -- Áp dụng quy tắc D3 Most Restrictive
    CASE 
        WHEN p.status IN ('banned', 'disabled') THEN '9999-12-31 23:59:59+00'::timestamptz
        WHEN p.status = 'locked' THEN COALESCE(p.locked_until, a.lockout_end, now() + interval '15 minutes')
        ELSE a.lockout_end
    END AS lockout_end,
    COALESCE(a.lockout_enabled, true),
    GREATEST(COALESCE(a.access_failed_count, 0), COALESCE(p.failed_login_count, 0)),
    -- Áp dụng D1: Chuẩn hóa external_subject thành canonical UUID string
    p.id::text AS external_subject,
    a.legacy_keycloak_subject,
    p.display_name,
    p.status,
    p.lock_reason,
    p.ban_reason,
    p.last_failed_login_at,
    p.last_login_at,
    COALESCE(a.password_reset_required, false),
    p.row_version,
    LEAST(p.created_at, COALESCE(a.created_at, p.created_at)),
    GREATEST(p.updated_at, COALESCE(a.updated_at, p.updated_at))
FROM public.users p
LEFT JOIN auth.users a ON p.id = a.id
ON CONFLICT (id) DO NOTHING;

-- ----------------------------------------------------------------------------
-- BƯỚC 6: CẬP NHẬT FOREIGN KEYS TRỎ SANG IDENTITY.USERS
-- ----------------------------------------------------------------------------
ALTER TABLE identity.user_claims DROP CONSTRAINT IF EXISTS "FK_user_claims_users_user_id";
ALTER TABLE identity.user_claims ADD CONSTRAINT "FK_user_claims_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.user_logins DROP CONSTRAINT IF EXISTS "FK_user_logins_users_user_id";
ALTER TABLE identity.user_logins ADD CONSTRAINT "FK_user_logins_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.user_tokens DROP CONSTRAINT IF EXISTS "FK_user_tokens_users_user_id";
ALTER TABLE identity.user_tokens ADD CONSTRAINT "FK_user_tokens_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.organization_members DROP CONSTRAINT IF EXISTS "FK_organization_members_users_user_id";
ALTER TABLE identity.organization_members ADD CONSTRAINT "FK_organization_members_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.user_roles DROP CONSTRAINT IF EXISTS "FK_user_roles_users_user_id";
ALTER TABLE identity.user_roles ADD CONSTRAINT "FK_user_roles_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.user_permissions DROP CONSTRAINT IF EXISTS "FK_user_permissions_users_user_id";
ALTER TABLE identity.user_permissions ADD CONSTRAINT "FK_user_permissions_users_user_id" FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE;

ALTER TABLE identity.audit_logs DROP CONSTRAINT IF EXISTS "FK_audit_logs_users_actor_user_id";
ALTER TABLE identity.audit_logs ADD CONSTRAINT "FK_audit_logs_users_actor_user_id" FOREIGN KEY (actor_user_id) REFERENCES identity.users(id) ON DELETE SET NULL;

-- ----------------------------------------------------------------------------
-- BƯỚC 7: THIẾT LẬP COMPATIBILITY VIEWS TẠI PUBLIC VÀ INSTEAD OF TRIGGERS
-- ----------------------------------------------------------------------------
-- Đổi tên public.users cũ sang backup
ALTER TABLE public.users RENAME TO users_legacy_backup;

-- Tạo View public.users trỏ sang identity.users
CREATE OR REPLACE VIEW public.users AS
SELECT 
    id, external_subject, email, display_name, status,
    security_stamp, lockout_end AS locked_until, lock_reason, ban_reason,
    access_failed_count AS failed_login_count, last_failed_login_at, last_login_at,
    row_version, created_at, updated_at
FROM identity.users;

-- INSTEAD OF UPDATE trigger trên public.users
CREATE OR REPLACE FUNCTION public.trg_users_view_update()
RETURNS trigger AS $$
BEGIN
    UPDATE identity.users
    SET external_subject = COALESCE(NEW.external_subject, external_subject),
        email = COALESCE(NEW.email, email),
        normalized_email = UPPER(TRIM(COALESCE(NEW.email, email))),
        display_name = COALESCE(NEW.display_name, display_name),
        status = COALESCE(NEW.status, status),
        security_stamp = COALESCE(NEW.security_stamp, security_stamp),
        lockout_end = COALESCE(NEW.locked_until, lockout_end),
        lock_reason = COALESCE(NEW.lock_reason, lock_reason),
        ban_reason = COALESCE(NEW.ban_reason, ban_reason),
        access_failed_count = COALESCE(NEW.failed_login_count, access_failed_count),
        last_failed_login_at = COALESCE(NEW.last_failed_login_at, last_failed_login_at),
        last_login_at = COALESCE(NEW.last_login_at, last_login_at),
        row_version = NEW.row_version,
        updated_at = now()
    WHERE id = OLD.id;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_users_view_update_trg
INSTEAD OF UPDATE ON public.users
FOR EACH ROW EXECUTE FUNCTION public.trg_users_view_update();

-- INSTEAD OF INSERT trigger trên public.users
CREATE OR REPLACE FUNCTION public.trg_users_view_insert()
RETURNS trigger AS $$
BEGIN
    INSERT INTO identity.users (
        id, user_name, normalized_user_name, email, normalized_email,
        external_subject, display_name, status, security_stamp,
        lockout_end, lock_reason, ban_reason, access_failed_count,
        last_failed_login_at, last_login_at, row_version, created_at, updated_at
    ) VALUES (
        NEW.id,
        NEW.email,
        UPPER(TRIM(NEW.email)),
        NEW.email,
        UPPER(TRIM(NEW.email)),
        COALESCE(NEW.external_subject, NEW.id::text),
        NEW.display_name,
        COALESCE(NEW.status, 'active'),
        NEW.security_stamp,
        NEW.locked_until,
        NEW.lock_reason,
        NEW.ban_reason,
        COALESCE(NEW.failed_login_count, 0),
        NEW.last_failed_login_at,
        NEW.last_login_at,
        COALESCE(NEW.row_version, 1),
        COALESCE(NEW.created_at, now()),
        COALESCE(NEW.updated_at, now())
    );
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_users_view_insert_trg
INSTEAD OF INSERT ON public.users
FOR EACH ROW EXECUTE FUNCTION public.trg_users_view_insert();

-- INSTEAD OF DELETE trigger trên public.users
CREATE OR REPLACE FUNCTION public.trg_users_view_delete()
RETURNS trigger AS $$
BEGIN
    DELETE FROM identity.users WHERE id = OLD.id;
    RETURN OLD;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_users_view_delete_trg
INSTEAD OF DELETE ON public.users
FOR EACH ROW EXECUTE FUNCTION public.trg_users_view_delete();

-- Compatibility Views cho các bảng RBAC và tổ chức (tự động updatable)
CREATE OR REPLACE VIEW public.roles AS SELECT * FROM identity.roles;
CREATE OR REPLACE VIEW public.permissions AS SELECT * FROM identity.permissions;
CREATE OR REPLACE VIEW public.role_permissions AS SELECT * FROM identity.role_permissions;
CREATE OR REPLACE VIEW public.user_roles AS SELECT * FROM identity.user_roles;
CREATE OR REPLACE VIEW public.user_permissions AS SELECT * FROM identity.user_permissions;
CREATE OR REPLACE VIEW public.organizations AS SELECT * FROM identity.organizations;
CREATE OR REPLACE VIEW public.organization_members AS SELECT * FROM identity.organization_members;
CREATE OR REPLACE VIEW public.sessions AS SELECT * FROM identity.sessions;
CREATE OR REPLACE VIEW public.audit_logs AS SELECT * FROM identity.audit_logs;
CREATE OR REPLACE VIEW public.cutover_state AS SELECT * FROM identity.cutover_state;
CREATE OR REPLACE VIEW public.outbox_events AS SELECT * FROM identity.outbox_events;

-- ----------------------------------------------------------------------------
-- BƯỚC 8: TẠO BẢNG __EFMigrationsHistory CHO SCHEMA IDENTITY
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS identity."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
    "ProductVersion" character varying(32) NOT NULL
);

-- Sao chép lịch sử migration cũ từ public sang identity
INSERT INTO identity."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
SELECT "MigrationId", "ProductVersion"
FROM public."__EFMigrationsHistory"
WHERE "MigrationId" IN (
    '20260815095951_InitialIdentitySchema',
    '20260816054335_AddSessionsExternalSubject',
    '20260816055612_AddIdentityRbacSchema',
    '20260816070000_AddCutoverState',
    '20260906110756_InitialAuthSchema',
    '20261021144553_OpenIddictTokenTypeMaxLength150'
) OR "MigrationId" LIKE '%Identity%' OR "MigrationId" LIKE '%Auth%' OR "MigrationId" LIKE '%OpenIddict%'
ON CONFLICT ("MigrationId") DO NOTHING;

-- Đánh dấu hoàn tất migration Expand
INSERT INTO identity."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261109000000_ConsolidateIdentitySchema', '9.0.3')
ON CONFLICT ("MigrationId") DO NOTHING;

COMMIT;
