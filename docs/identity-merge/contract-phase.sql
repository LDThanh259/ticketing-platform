-- ============================================================================
-- MASTER CONTRACT SCRIPT: PHASE 5 (CONTRACT PHASE & CLEANUP)
-- Database: ticketing_dev
-- Designed according to docs/identity-merge/A8.md (Section 3.6)
-- ============================================================================

\set ON_ERROR_STOP on
SET statement_timeout = '30s';
SET lock_timeout = '2s';

-- 1. Cấu hình search_path mức database và role
ALTER DATABASE ticketing_dev SET search_path = identity, public;
ALTER ROLE postgres SET search_path = identity, public;

BEGIN TRANSACTION;

-- 2. Đảm bảo trigger auto-fill canonical subject và normalized fields trên identity.users
CREATE OR REPLACE FUNCTION identity.trg_users_default_external_subject()
RETURNS trigger AS $$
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
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_users_default_external_subject_trg ON identity.users;
CREATE TRIGGER trg_users_default_external_subject_trg
BEFORE INSERT ON identity.users
FOR EACH ROW EXECUTE FUNCTION identity.trg_users_default_external_subject();

-- 3. Xóa bỏ 12 Compatibility Views tại schema public
DROP VIEW IF EXISTS public.users CASCADE;
DROP VIEW IF EXISTS public.roles CASCADE;
DROP VIEW IF EXISTS public.permissions CASCADE;
DROP VIEW IF EXISTS public.role_permissions CASCADE;
DROP VIEW IF EXISTS public.user_roles CASCADE;
DROP VIEW IF EXISTS public.user_permissions CASCADE;
DROP VIEW IF EXISTS public.organizations CASCADE;
DROP VIEW IF EXISTS public.organization_members CASCADE;
DROP VIEW IF EXISTS public.sessions CASCADE;
DROP VIEW IF EXISTS public.audit_logs CASCADE;
DROP VIEW IF EXISTS public.cutover_state CASCADE;
DROP VIEW IF EXISTS public.outbox_events CASCADE;

-- 4. Xóa các hàm trigger view cũ ở schema public
DROP FUNCTION IF EXISTS public.trg_users_view_update() CASCADE;
DROP FUNCTION IF EXISTS public.trg_users_view_insert() CASCADE;
DROP FUNCTION IF EXISTS public.trg_users_view_delete() CASCADE;

-- 5. Xóa bảng backup legacy
DROP TABLE IF EXISTS public.users_legacy_backup CASCADE;

-- 6. Xóa schema auth cũ
DROP SCHEMA IF EXISTS auth CASCADE;

-- 7. Ghi nhận mốc hoàn tất Contract Phase vào migration history
INSERT INTO identity."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261109000001_FinalizeContractPhase', '9.0.3')
ON CONFLICT ("MigrationId") DO NOTHING;

COMMIT;
