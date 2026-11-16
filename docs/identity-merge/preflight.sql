-- =============================================================================
-- KỊCH BẢN ĐỐI SOÁT CHỈ ĐỌC TRƯỚC HỢP NHẤT SCHEMA IDENTITY (PREFLIGHT AUDIT)
-- Mã tài liệu: docs/identity-merge/preflight.sql
-- Subagent: A6 - Runbook Đối soát & Khảo sát Dữ liệu Thực tế
-- Dự án: Ticketing Platform - Module Identity Consolidation
-- Ngày lập: 08/11/2026
-- 
-- MỤC ĐÍCH:
--   Thực hiện khảo sát, đối soát và đo lường toàn diện 100% dữ liệu giữa 2 schema
--   `auth` (ASP.NET Identity + OpenIddict) và `public` (RBAC + Profile nghiệp vụ).
--   Cung cấp số liệu định lượng phục vụ các quyết định kiến trúc D1 -> D7 và
--   lập kế hoạch cutover migration (Giai đoạn 0 -> Giai đoạn 3).
--
-- QUY TẮC AN TOÀN TUYỆT ĐỐI CHO VẬN HÀNH:
--   1. Giao dịch CHỈ ĐỌC (READ ONLY) với mức cô lập REPEATABLE READ (chụp snapshot dữ liệu nhất quán).
--   2. Bật giới hạn thời gian thực thi (statement_timeout = '30s') chống nghẽn DB.
--   3. Tuyệt đối KHÔNG INSERT / UPDATE / DELETE / ALTER / DROP / DDL.
--   4. Kết thúc bằng COMMIT; (hoặc ROLLBACK;) an toàn.
--   5. Khuyến cáo chạy trên READ REPLICA hoặc ngoài giờ cao điểm (Off-peak hours).
--
-- LƯU Ý XÁC NHẬN:
--   [Cần đo] SCRIPT NÀY LÀ MẪU CHỈ ĐỌC CHƯA CHẠY TRÊN DATABASE PRODUCTION/STAGING.
--   DBA / OPERATOR LÀ NGƯỜI DUY NHẤT ĐƯỢC PHÉP CHẠY VÀ GHI NHẬN KẾT QUẢ VÀO A6.MD.
-- =============================================================================

-- Thiết lập phiên giao dịch an toàn chỉ đọc
BEGIN TRANSACTION READ ONLY ISOLATION LEVEL REPEATABLE READ;
SET statement_timeout = '30s';

-- =============================================================================
-- PHẦN 1: KHẢO SÁT MÔI TRƯỜNG & DANH MỤC SCHEMA (ENVIRONMENT & SCHEMA CATALOG)
-- =============================================================================

-- 1.1 Khảo sát thông tin phiên kết nối, Database, User, Search Path và Version
SELECT 
    current_database() AS "1.1 Database Name",
    current_schema() AS "1.1 Current Schema",
    current_user AS "1.1 Current User",
    session_user AS "1.1 Session User",
    current_setting('search_path') AS "1.1 Search Path",
    version() AS "1.1 PostgreSQL Version";

-- 1.2 Danh mục bảng vật lý thực tế đang tồn tại trong schema auth và public
SELECT 
    table_schema AS "1.2 Schema",
    table_name AS "1.2 Table Name",
    table_type AS "1.2 Type"
FROM information_schema.tables
WHERE table_schema IN ('auth', 'public')
  AND table_type = 'BASE TABLE'
ORDER BY table_schema, table_name;

-- 1.3 Kiểm tra sự hiện diện của 6 bảng đối tượng trọng tâm
SELECT 
    expected.schema_name AS "1.3 Target Schema",
    expected.table_name AS "1.3 Target Table",
    CASE 
        WHEN t.table_name IS NOT NULL THEN 'EXISTS (Sẵn sàng)' 
        ELSE 'MISSING (Thiếu bảng)' 
    END AS "1.3 Status"
FROM (
    VALUES 
        ('auth', 'users'),
        ('public', 'users'),
        ('auth', 'roles'),
        ('public', 'roles'),
        ('auth', 'user_roles'),
        ('public', 'user_roles')
) AS expected(schema_name, table_name)
LEFT JOIN information_schema.tables t
    ON t.table_schema = expected.schema_name 
   AND t.table_name = expected.table_name
ORDER BY expected.schema_name, expected.table_name;


-- =============================================================================
-- PHẦN 2: ĐẾM SỐ DÒNG CÁC BẢNG TRỌNG TÂM & BẢNG PHỤ TRỢ (ROW COUNTS)
-- =============================================================================

-- 2.1 Đếm số dòng của 6 bảng trọng tâm (Core 6 Tables)
SELECT 'auth.users' AS "2.1 Table Name", count(*) AS "2.1 Total Rows" FROM auth.users
UNION ALL SELECT 'public.users', count(*) FROM public.users
UNION ALL SELECT 'auth.roles', count(*) FROM auth.roles
UNION ALL SELECT 'public.roles', count(*) FROM public.roles
UNION ALL SELECT 'auth.user_roles', count(*) FROM auth.user_roles
UNION ALL SELECT 'public.user_roles', count(*) FROM public.user_roles
ORDER BY "2.1 Table Name";

-- 2.2 Đếm số dòng toàn bộ các bảng liên đới trong module Identity (11 bảng auth + 12 bảng public/cutover)
SELECT 'auth.user_claims' AS "2.2 Table Name", count(*) AS "2.2 Total Rows" FROM auth.user_claims
UNION ALL SELECT 'auth.user_logins', count(*) FROM auth.user_logins
UNION ALL SELECT 'auth.role_claims', count(*) FROM auth.role_claims
UNION ALL SELECT 'auth.user_tokens', count(*) FROM auth.user_tokens
UNION ALL SELECT 'auth.openiddict_applications', count(*) FROM auth.openiddict_applications
UNION ALL SELECT 'auth.openiddict_authorizations', count(*) FROM auth.openiddict_authorizations
UNION ALL SELECT 'auth.openiddict_scopes', count(*) FROM auth.openiddict_scopes
UNION ALL SELECT 'auth.openiddict_tokens', count(*) FROM auth.openiddict_tokens
UNION ALL SELECT 'public.sessions', count(*) FROM public.sessions
UNION ALL SELECT 'public.organizations', count(*) FROM public.organizations
UNION ALL SELECT 'public.organization_members', count(*) FROM public.organization_members
UNION ALL SELECT 'public.permissions', count(*) FROM public.permissions
UNION ALL SELECT 'public.role_permissions', count(*) FROM public.role_permissions
UNION ALL SELECT 'public.user_permissions', count(*) FROM public.user_permissions
UNION ALL SELECT 'public.audit_logs', count(*) FROM public.audit_logs
UNION ALL SELECT 'public.outbox_events', count(*) FROM public.outbox_events
UNION ALL SELECT 'public.cutover_state', count(*) FROM public.cutover_state
ORDER BY "2.2 Table Name";


-- =============================================================================
-- PHẦN 3: KHẢO SÁT CHÊNH LỆCH USER ID GIỮA 2 BÊN (USER ID OVERLAP & DISCREPANCY)
-- =============================================================================

-- 3.1 Tổng hợp phân bố User ID (Khớp cả hai bên vs Chỉ có ở một bên)
SELECT 
    COUNT(CASE WHEN a.id IS NOT NULL AND p.id IS NOT NULL THEN 1 END) AS "3.1 Matched Both Sides",
    COUNT(CASE WHEN a.id IS NOT NULL AND p.id IS NULL THEN 1 END) AS "3.1 Only in auth.users",
    COUNT(CASE WHEN a.id IS NULL AND p.id IS NOT NULL THEN 1 END) AS "3.1 Only in public.users",
    COUNT(*) AS "3.1 Total Unique User IDs"
FROM auth.users a
FULL OUTER JOIN public.users p ON a.id = p.id;

-- 3.2 Chi tiết 50 User chỉ có ở auth.users (Không có profile nghiệp vụ ở public.users)
SELECT 
    a.id AS "3.2 Auth User ID",
    a.email AS "3.2 Email",
    a.user_name AS "3.2 Username",
    a.email_confirmed AS "3.2 Email Confirmed",
    a.legacy_keycloak_subject AS "3.2 Legacy KC Sub",
    a.created_at AS "3.2 Created At",
    'ONLY_IN_AUTH (Chưa đồng bộ sang profile nghiệp vụ)' AS "3.2 Diagnosis"
FROM auth.users a
LEFT JOIN public.users p ON a.id = p.id
WHERE p.id IS NULL
ORDER BY a.created_at DESC
LIMIT 50;

-- 3.3 Chi tiết 50 User chỉ có ở public.users (Không có tài khoản xác thực ở auth.users)
-- ĐỐI TƯỢNG ĐẶC BIỆT: Admin bootstrap ban đầu hoặc dữ liệu Keycloak cũ chưa import
SELECT 
    p.id AS "3.3 Public User ID",
    p.email AS "3.3 Email",
    p.external_subject AS "3.3 External Subject",
    p.display_name AS "3.3 Display Name",
    p.status AS "3.3 Business Status",
    p.created_at AS "3.3 Created At",
    'ONLY_IN_PUBLIC (Thiếu auth credentials - F9 / Admin Bootstrap)' AS "3.3 Diagnosis"
FROM public.users p
LEFT JOIN auth.users a ON p.id = a.id
WHERE a.id IS NULL
ORDER BY p.created_at DESC
LIMIT 50;


-- =============================================================================
-- PHẦN 4: KHẢO SÁT EMAIL VÀ XUNG ĐỘT (EMAIL MISMATCH, CONFLICTS & DUPLICATES)
-- =============================================================================

-- 4.1 Cùng User ID nhưng email lệch (so sánh an toàn NULL với IS DISTINCT FROM sau chuẩn hóa LOWER + TRIM)
SELECT 
    a.id AS "4.1 User ID",
    a.email AS "4.1 Auth Email",
    p.email AS "4.1 Public Email",
    a.normalized_email AS "4.1 Auth Normalized Email",
    a.email_confirmed AS "4.1 Auth Email Confirmed",
    p.status AS "4.1 Public Status",
    CASE 
        WHEN a.email IS NULL THEN 'AUTH_EMAIL_IS_NULL'
        WHEN p.email IS NULL THEN 'PUBLIC_EMAIL_IS_NULL'
        ELSE 'EMAIL_CONTENT_MISMATCH'
    END AS "4.1 Mismatch Category"
FROM auth.users a
JOIN public.users p ON a.id = p.id
WHERE LOWER(TRIM(COALESCE(a.email, ''))) IS DISTINCT FROM LOWER(TRIM(COALESCE(p.email, '')))
ORDER BY a.id;

-- 4.2 Thống kê số lượng xung đột nghiêm trọng: CÙNG EMAIL NHƯNG KHÁC USER ID (Quyết định D7)
-- PHÂN BIỆT RÕ: Số cặp join vs Số user duy nhất bị ảnh hưởng
WITH conflicting_email_pairs AS (
    SELECT 
        a.id AS auth_id,
        p.id AS public_id,
        LOWER(TRIM(a.email)) AS clean_email
    FROM auth.users a
    JOIN public.users p 
      ON LOWER(TRIM(a.email)) = LOWER(TRIM(p.email))
     AND a.id <> p.id
    WHERE a.email IS NOT NULL AND TRIM(a.email) <> ''
      AND p.email IS NOT NULL AND TRIM(p.email) <> ''
)
SELECT 
    COUNT(*) AS "4.2 Total Conflicting Pairs (Cartesian)",
    COUNT(DISTINCT auth_id) AS "4.2 Distinct auth.users Affected",
    COUNT(DISTINCT public_id) AS "4.2 Distinct public.users Affected",
    COUNT(DISTINCT clean_email) AS "4.2 Distinct Conflicting Emails"
FROM conflicting_email_pairs;

-- 4.3 Chi tiết các ca trùng email nhưng khác ID (Cần can thiệp thủ công theo D7 trước khi gộp bảng)
SELECT 
    a.id AS "4.3 Auth User ID",
    p.id AS "4.3 Public User ID",
    a.email AS "4.3 Auth Email",
    p.email AS "4.3 Public Email",
    p.external_subject AS "4.3 Public External Subject",
    p.status AS "4.3 Public Status",
    a.email_confirmed AS "4.3 Auth Email Confirmed",
    a.created_at AS "4.3 Auth Created At",
    p.created_at AS "4.3 Public Created At"
FROM auth.users a
JOIN public.users p 
  ON LOWER(TRIM(a.email)) = LOWER(TRIM(p.email))
 AND a.id <> p.id
WHERE a.email IS NOT NULL AND TRIM(a.email) <> ''
  AND p.email IS NOT NULL AND TRIM(p.email) <> ''
ORDER BY LOWER(TRIM(a.email)), a.created_at;

-- 4.4 Trùng lặp email trong nội bộ auth.users (Sau LOWER+TRIM, loại bỏ NULL/rỗng)
SELECT 
    LOWER(TRIM(email)) AS "4.4 Clean Email",
    COUNT(*) AS "4.4 Duplicate Count",
    array_agg(id::text) AS "4.4 Auth User IDs",
    array_agg(email) AS "4.4 Raw Emails"
FROM auth.users
WHERE email IS NOT NULL AND TRIM(email) <> ''
GROUP BY LOWER(TRIM(email))
HAVING COUNT(*) > 1;

-- 4.5 Trùng lặp email trong nội bộ public.users (Sau LOWER+TRIM, loại bỏ NULL/rỗng)
SELECT 
    LOWER(TRIM(email)) AS "4.5 Clean Email",
    COUNT(*) AS "4.5 Duplicate Count",
    array_agg(id::text) AS "4.5 Public User IDs",
    array_agg(email) AS "4.5 Raw Emails",
    array_agg(status) AS "4.5 Statuses"
FROM public.users
WHERE email IS NOT NULL AND TRIM(email) <> ''
GROUP BY LOWER(TRIM(email))
HAVING COUNT(*) > 1;

-- 4.6 Thống kê số lượng email NULL hoặc RỖNG (Blank) tại mỗi bên
SELECT 
    'auth.users' AS "4.6 Table Name",
    COUNT(CASE WHEN email IS NULL THEN 1 END) AS "4.6 NULL Email Count",
    COUNT(CASE WHEN email IS NOT NULL AND TRIM(email) = '' THEN 1 END) AS "4.6 Blank Email Count"
FROM auth.users
UNION ALL
SELECT 
    'public.users',
    COUNT(CASE WHEN email IS NULL THEN 1 END),
    COUNT(CASE WHEN email IS NOT NULL AND TRIM(email) = '' THEN 1 END)
FROM public.users;

-- 4.7 So sánh chuẩn hóa email với logic ASP.NET Core Identity (UPPER + TRIM)
-- Kiểm tra bất thường giữa auth.email và auth.normalized_email
SELECT 
    id AS "4.7 User ID",
    email AS "4.7 Raw Email",
    normalized_email AS "4.7 Stored Normalized Email",
    UPPER(TRIM(email)) AS "4.7 Expected Upper Email",
    'NORMALIZED_EMAIL_CORRUPTED' AS "4.7 Issue"
FROM auth.users
WHERE email IS NOT NULL 
  AND (normalized_email IS DISTINCT FROM UPPER(TRIM(email)))
LIMIT 50;

-- 4.8 Giả lập chuẩn hóa UPPER(TRIM(email)) trên public.users để dự báo xung đột Unique Index khi chuyển đổi
SELECT 
    UPPER(TRIM(email)) AS "4.8 Projected Upper Email",
    COUNT(*) AS "4.8 Duplicate Count",
    array_agg(id::text) AS "4.8 Public User IDs"
FROM public.users
WHERE email IS NOT NULL AND TRIM(email) <> ''
GROUP BY UPPER(TRIM(email))
HAVING COUNT(*) > 1;


-- =============================================================================
-- PHẦN 5: KHẢO SÁT ĐỊNH DANH EXTERNAL_SUBJECT & LEGACY_KEYCLOAK_SUBJECT
-- =============================================================================

-- 5.1 Phân loại định dạng của public.users.external_subject (Kiểm chứng Phát hiện F2 / Báo cáo A2)
SELECT 
    CASE 
        WHEN external_subject ~* '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN 'UUID_FORMAT'
        WHEN external_subject ~* '^[^@\s]+@[^@\s]+\.[^@\s]+$' THEN 'EMAIL_FORMAT (F2 Vulnerability)'
        ELSE 'OTHER_CUSTOM_FORMAT'
    END AS "5.1 Format Category",
    COUNT(*) AS "5.1 Record Count",
    ROUND(COUNT(*) * 100.0 / SUM(COUNT(*)) OVER (), 2) AS "5.1 Percentage (%)",
    COUNT(CASE WHEN external_subject = id::text THEN 1 END) AS "5.1 Matches User ID Directly",
    COUNT(CASE WHEN LOWER(TRIM(external_subject)) = LOWER(TRIM(email)) THEN 1 END) AS "5.1 Matches User Email Directly"
FROM public.users
GROUP BY 1
ORDER BY "5.1 Record Count" DESC;

-- 5.2 Mẫu các external_subject có định dạng bất thường (OTHER_CUSTOM_FORMAT) nếu có
SELECT 
    id AS "5.2 User ID",
    external_subject AS "5.2 External Subject",
    email AS "5.2 Email",
    status AS "5.2 Status",
    created_at AS "5.2 Created At"
FROM public.users
WHERE external_subject !~* '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
  AND external_subject !~* '^[^@\s]+@[^@\s]+\.[^@\s]+$'
LIMIT 50;

-- 5.3 Khảo sát tỷ lệ và cấu trúc legacy_keycloak_subject trong auth.users
SELECT 
    COUNT(*) AS "5.3 Total Auth Users",
    COUNT(legacy_keycloak_subject) AS "5.3 Has Legacy Keycloak Subject",
    COUNT(CASE WHEN legacy_keycloak_subject IS NULL THEN 1 END) AS "5.3 Null Legacy Subject (Local Reg)",
    COUNT(CASE WHEN legacy_keycloak_subject ~* '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN 1 END) AS "5.3 Legacy Subject is UUID",
    COUNT(CASE WHEN legacy_keycloak_subject = id::text THEN 1 END) AS "5.3 Legacy Subject Matches ID"
FROM auth.users;

-- 5.4 Đối chiếu giữa public.users.external_subject và auth.users.legacy_keycloak_subject
SELECT 
    COUNT(*) AS "5.4 Matched Both Sides User Count",
    COUNT(CASE WHEN p.external_subject = a.legacy_keycloak_subject THEN 1 END) AS "5.4 ExternalSub == LegacyKeycloakSub",
    COUNT(CASE WHEN p.external_subject IS DISTINCT FROM a.legacy_keycloak_subject THEN 1 END) AS "5.4 ExternalSub != LegacyKeycloakSub",
    COUNT(CASE WHEN p.external_subject = a.id::text THEN 1 END) AS "5.4 ExternalSub == User ID (UUID)"
FROM auth.users a
JOIN public.users p ON a.id = p.id;


-- =============================================================================
-- PHẦN 6: KHẢO SÁT TRẠNG THÁI, LOCKOUT VÀ MỒ CÔI (STATUS, LOCKOUT & ORPHANS)
-- =============================================================================

-- 6.1 Phân bố trạng thái nghiệp vụ public.users.status
SELECT 
    status AS "6.1 Business Status",
    COUNT(*) AS "6.1 User Count",
    ROUND(COUNT(*) * 100.0 / SUM(COUNT(*)) OVER (), 2) AS "6.1 Percentage (%)"
FROM public.users
GROUP BY status
ORDER BY "6.1 User Count" DESC;

-- 6.2 Ma trận chéo giữa Trạng thái nghiệp vụ và Trạng thái xác thực/Lockout trong auth.users
SELECT 
    p.status AS "6.2 Business Status",
    COUNT(*) AS "6.2 Total Users",
    COUNT(CASE WHEN a.email_confirmed = true THEN 1 END) AS "6.2 Auth Email Confirmed (True)",
    COUNT(CASE WHEN a.email_confirmed = false THEN 1 END) AS "6.2 Auth Email Confirmed (False)",
    COUNT(CASE WHEN a.lockout_end IS NOT NULL AND a.lockout_end > NOW() THEN 1 END) AS "6.2 Auth Currently Locked Out",
    COUNT(CASE WHEN a.lockout_end IS NULL OR a.lockout_end <= NOW() THEN 1 END) AS "6.2 Auth Not Locked Out",
    COUNT(CASE WHEN p.locked_until IS NOT NULL AND p.locked_until > NOW() THEN 1 END) AS "6.2 Business Currently Locked",
    COUNT(CASE WHEN p.locked_until IS NULL OR p.locked_until <= NOW() THEN 1 END) AS "6.2 Business Not Locked"
FROM public.users p
JOIN auth.users a ON p.id = a.id
GROUP BY p.status
ORDER BY p.status;

-- 6.3 Ca bất thường 1: status = 'locked' nhưng locked_until IS NULL hoặc đã quá hạn khóa
SELECT 
    id AS "6.3 User ID",
    email AS "6.3 Email",
    status AS "6.3 Status",
    locked_until AS "6.3 Locked Until",
    lock_reason AS "6.3 Lock Reason",
    'STATUS_LOCKED_BUT_LOCK_TIME_EXPIRED_OR_NULL' AS "6.3 Diagnosis"
FROM public.users
WHERE status = 'locked' 
  AND (locked_until IS NULL OR locked_until <= NOW());

-- 6.4 Ca bất thường 2: Lệch trạng thái kích hoạt (status = 'pending' nhưng auth.email_confirmed = true)
SELECT 
    p.id AS "6.4 User ID",
    p.email AS "6.4 Email",
    p.status AS "6.4 Business Status",
    a.email_confirmed AS "6.4 Auth Email Confirmed",
    'PENDING_BUSINESS_BUT_AUTH_CONFIRMED' AS "6.4 Diagnosis"
FROM public.users p
JOIN auth.users a ON p.id = a.id
WHERE p.status = 'pending' AND a.email_confirmed = true;

-- 6.5 Ca bất thường 3: status = 'active' nhưng auth.email_confirmed = false
SELECT 
    p.id AS "6.5 User ID",
    p.email AS "6.5 Email",
    p.status AS "6.5 Business Status",
    a.email_confirmed AS "6.5 Auth Email Confirmed",
    'ACTIVE_BUSINESS_BUT_AUTH_UNCONFIRMED' AS "6.5 Diagnosis"
FROM public.users p
JOIN auth.users a ON p.id = a.id
WHERE p.status = 'active' AND a.email_confirmed = false;

-- 6.6 Ca bất thường 4 (Hổng bảo mật F4): User bị 'banned' hoặc 'disabled' ở public.users nhưng auth.users KHÔNG bị khóa
SELECT 
    p.id AS "6.6 User ID",
    p.email AS "6.6 Email",
    p.status AS "6.6 Business Status",
    p.ban_reason AS "6.6 Ban Reason",
    a.lockout_end AS "6.6 Auth Lockout End",
    a.lockout_enabled AS "6.6 Auth Lockout Enabled",
    'VULN_F4_USER_BANNED_IN_PUBLIC_BUT_UNLOCKED_IN_AUTH' AS "6.6 Vulnerability Flag"
FROM public.users p
JOIN auth.users a ON p.id = a.id
WHERE p.status IN ('banned', 'disabled')
  AND (a.lockout_end IS NULL OR a.lockout_end <= NOW());

-- 6.7 Khảo sát số lần login sai lệch giữa auth.access_failed_count và public.failed_login_count
SELECT 
    COUNT(*) AS "6.7 Total Compared",
    COUNT(CASE WHEN a.access_failed_count = p.failed_login_count THEN 1 END) AS "6.7 Counts Matched",
    COUNT(CASE WHEN a.access_failed_count <> p.failed_login_count THEN 1 END) AS "6.7 Counts Mismatched",
    MAX(a.access_failed_count) AS "6.7 Max Auth Access Failed Count",
    MAX(p.failed_login_count) AS "6.7 Max Public Failed Login Count"
FROM auth.users a
JOIN public.users p ON a.id = p.id;

-- 6.8 Kiểm tra bản ghi mồ côi (Orphans Analysis)
-- 6.8.1 Users trong public.users không có role nào trong public.user_roles
SELECT 
    COUNT(*) AS "6.8.1 Users Without Any Role in public.user_roles"
FROM public.users p
LEFT JOIN public.user_roles ur ON p.id = ur.user_id
WHERE ur.user_id IS NULL;

-- 6.8.2 User roles trong public.user_roles trỏ tới user_id không tồn tại trong public.users
SELECT 
    ur.id AS "6.8.2 User Role ID",
    ur.user_id AS "6.8.2 Dangling User ID",
    ur.role_id AS "6.8.2 Role ID",
    'DANGLING_USER_ROLE_NO_PARENT_USER' AS "6.8.2 Diagnosis"
FROM public.user_roles ur
LEFT JOIN public.users p ON ur.user_id = p.id
WHERE p.id IS NULL;

-- 6.8.3 Sessions có user_id IS NOT NULL nhưng không tồn tại trong public.users (Do sessions không có FK vật lý!)
SELECT 
    COUNT(*) AS "6.8.3 Orphan Sessions Count (No public.users)"
FROM public.sessions s
LEFT JOIN public.users p ON s.user_id = p.id
WHERE s.user_id IS NOT NULL AND p.id IS NULL;

-- 6.8.4 Audit logs có actor_user_id không tồn tại trong public.users
SELECT 
    COUNT(*) AS "6.8.4 Orphan Audit Logs Count (No public.users)"
FROM public.audit_logs al
LEFT JOIN public.users p ON al.actor_user_id = p.id
WHERE al.actor_user_id IS NOT NULL AND p.id IS NULL;

-- 6.8.5 Organization members trỏ tới user_id không tồn tại trong public.users
SELECT 
    COUNT(*) AS "6.8.5 Orphan Organization Members Count"
FROM public.organization_members om
LEFT JOIN public.users p ON om.user_id = p.id
WHERE p.id IS NULL;


-- =============================================================================
-- PHẦN 7: KHẢO SÁT DỮ LIỆU ROLE & OPENIDDICT (ROLES & OPENIDDICT METRICS)
-- =============================================================================

-- 7.1 Kiểm chứng dữ liệu các bảng role phía auth (Kiểm chứng giả thuyết F6 & Quyết định D6)
SELECT 'auth.roles' AS "7.1 Table Name", count(*) AS "7.1 Row Count" FROM auth.roles
UNION ALL SELECT 'auth.user_roles', count(*) FROM auth.user_roles
UNION ALL SELECT 'auth.role_claims', count(*) FROM auth.role_claims;

-- 7.2 Danh mục chi tiết các role trong public.roles và số lượng user gán thực tế
SELECT 
    r.id AS "7.2 Role ID",
    r.name AS "7.2 Role Name",
    r.scope AS "7.2 Scope",
    r.is_system AS "7.2 Is System",
    COUNT(ur.id) AS "7.2 Assigned User Count"
FROM public.roles r
LEFT JOIN public.user_roles ur ON r.id = ur.role_id
GROUP BY r.id, r.name, r.scope, r.is_system
ORDER BY "7.2 Assigned User Count" DESC, r.name;

-- 7.3 Thống kê OpenIddict Applications đã đăng ký trong hệ thống
SELECT 
    "ClientId" AS "7.3 Client ID",
    "ApplicationType" AS "7.3 App Type",
    "ClientType" AS "7.3 Client Type",
    "DisplayName" AS "7.3 Display Name"
FROM auth.openiddict_applications;

-- 7.4 Thống kê OpenIddict Authorizations theo Type và Status
SELECT 
    "Type" AS "7.4 Authorization Type",
    "Status" AS "7.4 Status",
    COUNT(*) AS "7.4 Total Count"
FROM auth.openiddict_authorizations
GROUP BY "Type", "Status"
ORDER BY "7.4 Total Count" DESC;

-- 7.5 Thống kê OpenIddict Tokens theo Type, Status và Hạn sử dụng (Kiểm tra nguy cơ tồn đọng token)
SELECT 
    "Type" AS "7.5 Token Type",
    "Status" AS "7.5 Status",
    COUNT(*) AS "7.5 Total Count",
    COUNT(CASE WHEN "ExpirationDate" < NOW() THEN 1 END) AS "7.5 Expired Tokens",
    COUNT(CASE WHEN "ExpirationDate" >= NOW() THEN 1 END) AS "7.5 Active Tokens",
    MIN("CreationDate") AS "7.5 Oldest Creation Date",
    MAX("CreationDate") AS "7.5 Newest Creation Date"
FROM auth.openiddict_tokens
GROUP BY "Type", "Status"
ORDER BY "7.5 Total Count" DESC;


-- =============================================================================
-- PHẦN 8: HẠ TẦNG DB, INDEXES, CONSTRAINTS, KÍCH THƯỚC VÀ KHÓA (DB INFRASTRUCTURE)
-- =============================================================================

-- 8.1 Kích thước vật lý đĩa cứng của các bảng, index và dung lượng tổng (Xếp theo dung lượng giảm dần)
SELECT 
    n.nspname AS "8.1 Schema",
    c.relname AS "8.1 Table Name",
    pg_size_pretty(pg_relation_size(c.oid)) AS "8.1 Table Size",
    pg_size_pretty(pg_indexes_size(c.oid)) AS "8.1 Indexes Size",
    pg_size_pretty(pg_total_relation_size(c.oid)) AS "8.1 Total Size",
    pg_total_relation_size(c.oid) AS "8.1 Raw Total Bytes"
FROM pg_class c
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname IN ('auth', 'public')
  AND c.relkind = 'r'
  AND c.relname IN (
      'users', 'roles', 'user_roles', 'user_claims', 'role_claims', 'user_logins', 'user_tokens',
      'openiddict_applications', 'openiddict_authorizations', 'openiddict_scopes', 'openiddict_tokens',
      'sessions', 'organizations', 'organization_members', 'permissions', 'role_permissions',
      'user_permissions', 'audit_logs', 'outbox_events', 'cutover_state'
  )
ORDER BY "8.1 Raw Total Bytes" DESC;

-- 8.2 Danh sách Foreign Keys đang trỏ vào bảng users và roles (Từ cả 2 schema)
SELECT 
    fn.nspname AS "8.2 Foreign Schema",
    fc.relname AS "8.2 Foreign Table",
    fa.attname AS "8.2 Foreign Column",
    pn.nspname AS "8.2 Primary Schema",
    pc.relname AS "8.2 Primary Table",
    pa.attname AS "8.2 Primary Column",
    con.conname AS "8.2 Constraint Name",
    CASE con.confdeltype
        WHEN 'a' THEN 'NO ACTION'
        WHEN 'r' THEN 'RESTRICT'
        WHEN 'c' THEN 'CASCADE'
        WHEN 'n' THEN 'SET NULL'
        WHEN 'd' THEN 'SET DEFAULT'
        ELSE con.confdeltype::text
    END AS "8.2 On Delete Rule"
FROM pg_constraint con
JOIN pg_class fc ON fc.oid = con.conrelid
JOIN pg_namespace fn ON fn.oid = fc.relnamespace
JOIN pg_class pc ON pc.oid = con.confrelid
JOIN pg_namespace pn ON pn.oid = pc.relnamespace
JOIN pg_attribute fa ON fa.attrelid = con.conrelid AND fa.attnum = con.conkey[1]
JOIN pg_attribute pa ON pa.attrelid = con.confrelid AND pa.attnum = con.confkey[1]
WHERE con.contype = 'f'
  AND pc.relname IN ('users', 'roles')
  AND pn.nspname IN ('auth', 'public')
ORDER BY pn.nspname, pc.relname, fc.relname;

-- 8.3 Kiểm tra các câu lệnh khóa (Lock Contention) hoặc Transaction dài đang chạy
SELECT 
    pid AS "8.3 PID",
    usename AS "8.3 User",
    client_addr AS "8.3 Client IP",
    state AS "8.3 State",
    now() - xact_start AS "8.3 Xact Duration",
    now() - query_start AS "8.3 Query Duration",
    wait_event_type AS "8.3 Wait Event Type",
    wait_event AS "8.3 Wait Event",
    left(query, 120) AS "8.3 Current Query Snippet"
FROM pg_stat_activity
WHERE state <> 'idle'
  AND pid <> pg_backend_pid()
ORDER BY 5 DESC NULLS LAST;

-- Kết thúc giao dịch an toàn chỉ đọc
COMMIT;
