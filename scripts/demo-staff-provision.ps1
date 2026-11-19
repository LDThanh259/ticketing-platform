# Cấp phát staff demo cho luồng check-in (chỉ ticketing_dev / Compose local).
#
# Vì sao cần script: các endpoint provisioning admission
# (`/api/admission/internal/gates`, `/api/admission/internal/assignments`) nằm sau policy
# `PrivilegedMfa` + permission `admission.assignment.manage`, mà local chưa có admin có
# password/MFA. Script ghi đúng 3 nhóm bản ghi cấu hình (không phải giao dịch):
#
#   1. identity.user_permissions : quyền `admission.checkin.execute` (scope organization)
#   2. gates                     : cổng của show (một cổng Active)
#   3. check_in_assignments      : phân công staff ↔ show ↔ cổng, trong thời hạn 1 ngày
#
# KHÔNG ghi check_ins / tickets / orders — kết quả check-in vẫn phải đi qua
# POST /api/admission/check-ins bằng tài khoản staff thật.
#
# Lệnh:
#   ./scripts/demo-staff-provision.ps1 -Email staff.demo@example.test `
#       -ShowId d1100000-0000-0000-0000-000000000002 -GateCode A1
#
# Idempotent: chạy lại không nhân bản cổng/phân công (upsert theo khóa tự nhiên).

param(
    [Parameter(Mandatory = $true)][string]$Email,
    [Parameter(Mandatory = $true)][Guid]$ShowId,
    [string]$GateCode = 'A1',
    [string]$GateName = 'Cổng chính A1',
    [string]$Permission = 'admission.checkin.execute',
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$envFile = Join-Path $repoRoot 'production/.env'
$composeValues = @{}
if (Test-Path -LiteralPath $envFile) {
    foreach ($line in Get-Content -LiteralPath $envFile) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
            $value = $Matches[2].Trim()
            if ($value.Length -ge 2 -and (($value.StartsWith('"') -and $value.EndsWith('"')) -or ($value.StartsWith("'") -and $value.EndsWith("'")))) {
                $value = $value.Substring(1, $value.Length - 2)
            }
            $composeValues[$Matches[1]] = $value
        }
    }
}
$database = if ($env:POSTGRES_DB) { $env:POSTGRES_DB } elseif ($composeValues.POSTGRES_DB) { $composeValues.POSTGRES_DB } else { 'ticketing_dev' }
$user = if ($env:POSTGRES_USER) { $env:POSTGRES_USER } elseif ($composeValues.POSTGRES_USER) { $composeValues.POSTGRES_USER } else { 'postgres' }
if ($database -cne 'ticketing_dev') { throw "Refused: database '$database' is not the local Compose database ticketing_dev." }

function Invoke-DevSql([string]$sql) {
    $sql | docker exec -i ticketing-postgres psql "-U" $user "-d" $database "-v" "ON_ERROR_STOP=1"
    if ($LASTEXITCODE -ne 0) { throw "psql failed with exit code $LASTEXITCODE." }
}

$probe = @"
SELECT u.id, u.status, u.email_confirmed, e."Title" AS event_title, e."OrganizationId"
FROM identity.users u
JOIN shows s ON true
JOIN events e ON e."Id" = s."EventId"
WHERE u.email = '$($Email.Replace("'", "''"))' AND s."Id" = '$ShowId';
"@
if ($Check) { Invoke-DevSql $probe; exit 0 }

$sql = @"
BEGIN;

-- 1) Quyền check-in (scope organization) cho staff.
INSERT INTO identity.user_permissions ("id","user_id","permission_id","org_id","effect","assigned_at","row_version")
SELECT gen_random_uuid(), u."id",
       (SELECT "id" FROM identity.permissions WHERE "key" = '$Permission'),
       e."OrganizationId", 'allow', now(), 0
FROM identity.users u
JOIN shows s ON s."Id" = '$ShowId'
JOIN events e ON e."Id" = s."EventId"
WHERE u.email = '$($Email.Replace("'", "''"))'
ON CONFLICT ("user_id", "permission_id", "org_id") WHERE "org_id" IS NOT NULL DO UPDATE
SET "effect" = 'allow', "row_version" = identity.user_permissions."row_version" + 1;

-- 2) Cổng của show (Active), tái sử dụng nếu đã tồn tại theo (ShowId, Code).
INSERT INTO gates ("Id","ShowId","Code","Name","Status","CreatedBy","CreatedAt","UpdatedAt")
SELECT gen_random_uuid(), '$ShowId', '$GateCode', '$($GateName.Replace("'", "''"))', 'Active', u."id", now(), now()
FROM identity.users u WHERE u.email = '$($Email.Replace("'", "''"))'
ON CONFLICT ("ShowId", "Code") DO UPDATE SET "Status" = 'Active', "Name" = EXCLUDED."Name", "UpdatedAt" = now();

-- 3) Phân công staff ↔ show ↔ cổng, hiệu lực 1 ngày kể từ bây giờ.
INSERT INTO check_in_assignments
    ("Id","StaffUserId","ShowId","GateId","OrganizationId","Permission","ValidFrom","ValidUntil","GrantedBy","CreatedAt","UpdatedAt")
SELECT gen_random_uuid(), u."id", '$ShowId', g."Id", e."OrganizationId", '$Permission',
       now() - interval '1 minute', now() + interval '1 day', u."id", now(), now()
FROM identity.users u
JOIN gates g ON g."ShowId" = '$ShowId' AND g."Code" = '$GateCode'
JOIN shows s ON s."Id" = '$ShowId'
JOIN events e ON e."Id" = s."EventId"
WHERE u.email = '$($Email.Replace("'", "''"))'
ON CONFLICT ("StaffUserId", "ShowId", "GateId") WHERE "RevokedAt" IS NULL DO UPDATE
SET "ValidFrom" = now() - interval '1 minute', "ValidUntil" = now() + interval '1 day',
    "RevokedAt" = NULL, "UpdatedAt" = now();

COMMIT;
"@

Invoke-DevSql $sql

Write-Host ''
Write-Host '--- Cấu hình sau khi cấp phát ---'
@"
SELECT u.email, g."Code" AS gate, g."Status" AS gate_status, a."Permission",
       a."ValidFrom"::date AS valid_from, a."ValidUntil"::date AS valid_until,
       p."key" AS granted_permission
FROM check_in_assignments a
JOIN identity.users u ON u."id" = a."StaffUserId"
JOIN gates g ON g."Id" = a."GateId"
LEFT JOIN identity.user_permissions up
       ON up."user_id" = u."id" AND up."org_id" = a."OrganizationId"
LEFT JOIN identity.permissions p ON p."id" = up."permission_id"
WHERE a."ShowId" = '$ShowId' AND u.email = '$($Email.Replace("'", "''"))' AND a."RevokedAt" IS NULL;
"@ | docker exec -i ticketing-postgres psql "-U" $user "-d" $database