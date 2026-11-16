-- ============================================================================
-- CUTOVER SCRIPT: HARD REVOCATION & FINALIZE (PHASE 4 - D2)
-- Database: ticketing_dev
-- ============================================================================

\set ON_ERROR_STOP on
SET statement_timeout = '30s';
SET lock_timeout = '2s';

BEGIN TRANSACTION;

-- 1. Thu hồi toàn bộ OpenIddict tokens cũ (D2: không dual sub, sub=email cũ bị revoke hoàn toàn)
UPDATE identity.openiddict_tokens 
SET "Status" = 'revoked', "RedemptionDate" = now() 
WHERE "Status" = 'valid';

-- 2. Thu hồi toàn bộ BFF sessions cũ
UPDATE identity.sessions 
SET revoked_at = now() 
WHERE revoked_at IS NULL;

-- 3. Ghi nhận trạng thái hoàn tất cutover
INSERT INTO identity.cutover_state (key, completed_at)
VALUES ('IDENTITY_CONSOLIDATION_CUTOVER_COMPLETED', now())
ON CONFLICT (key) DO UPDATE SET completed_at = EXCLUDED.completed_at;

COMMIT;
