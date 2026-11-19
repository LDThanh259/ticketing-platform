# Demo fee policy cho ticketing_dev (chỉ Compose local).
#
# Vì sao cần: fee_policies v2 (Active) đặt MinimumFeeMinor = 10000 cho CẢ ["VND","USD"].
# Đơn USD 5–19 USD = 500–1900 minor nên luôn nhỏ hơn 10000 ⇒ mọi checkout USD bị
# FEE_EXCEEDS_TICKET_SUBTOTAL. FeePolicyService.GetActiveForCurrencyAsync chỉ nhận
# ĐÚNG MỘT policy Active (SingleOrDefault), nên không thể thêm policy USD song song:
# script này phát hành v3 (Active, VND+USD, min = 0) và retire policy Active cũ.
#
# Lệnh:
#   ./scripts/demo-fee-policy.ps1
#
# Tính idempotent: chạy lại nhiều lần vẫn về đúng một policy Active (v3).
# Không chạm order/hold/ticket: order đã lưu snapshot FeePolicyId + FeePolicyVersion.

param(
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

if ($database -cne 'ticketing_dev') {
    throw "Refused: database '$database' is not the local Compose database ticketing_dev."
}

$policyId = 'a4f13f63-8128-4cbe-a3df-4cb173ff1c21'   # v3 — GUID cố định, idempotent
$before = @'
SELECT "Id", "Version", "Status", "MinimumFeeMinor", "CurrencyCodesJson" FROM fee_policies ORDER BY "Version";
'@

if ($Check) {
    Write-Host '--- fee_policies hiện tại ---'
    $before | docker exec -i ticketing-postgres psql "-U" $user "-d" $database
    exit 0
}

$sql = @"
BEGIN;

-- 1) Retire mọi policy đang Active (chỉ được đúng một Active tại một thời điểm).
UPDATE fee_policies SET "Status" = 'Retired'
WHERE "Status" = 'Active' AND "Id" <> '$policyId';

-- 2) Upsert demo policy v3: 10% phí, min = 0 (không có sàn theo VND), VND + USD.
INSERT INTO fee_policies ("Id","Version","Status","EffectiveFrom","EffectiveTo","FeeType","PercentageRate",
    "FixedPerOrderMinor","MinimumFeeMinor","MaximumFeeMinor","VatEnabled","VatRate","RoundingMode",
    "CurrencyCodesJson","FeeBearer","RefundFeeRulesJson","CreatedBy","CreatedAt","PublishedBy","PublishedAt","ChangeNote")
VALUES ('$policyId', 3, 'Active', now() - interval '1 minute', NULL, 'Percentage', 10,
    NULL, 0, NULL, false, NULL, 'HalfUp',
    '["VND", "USD"]'::jsonb, 'Organizer',
    '{"SystemError": true, "BuyerRequested": true, "OrganizerCancelled": true}'::jsonb,
    NULL, now(), NULL, now(),
    'Demo local: bo san phi toi thieu theo VND de cho phep don USD (PayPal sandbox) checkout; giu 10% nhu v1/v2.')
ON CONFLICT ("Id") DO UPDATE SET
    "Status" = 'Active', "EffectiveFrom" = now() - interval '1 minute', "EffectiveTo" = NULL,
    "PercentageRate" = 10, "MinimumFeeMinor" = 0, "MaximumFeeMinor" = NULL,
    "VatEnabled" = false, "VatRate" = NULL, "RoundingMode" = 'HalfUp',
    "CurrencyCodesJson" = '["VND", "USD"]'::jsonb, "FeeBearer" = 'Organizer',
    "PublishedAt" = now(), "ChangeNote" = EXCLUDED."ChangeNote";

-- 3) Chốt: đúng một policy Active và đó là v3.
DO `$`$ DECLARE active_count int; active_version int;
    BEGIN
        SELECT count(*), max("Version") INTO active_count, active_version FROM fee_policies WHERE "Status" = 'Active';
        IF active_count <> 1 OR active_version <> 3 THEN
            RAISE EXCEPTION 'Expected exactly one Active fee policy (v3), got % active / max version %', active_count, active_version;
        END IF;
    END `$`$;

COMMIT;
"@

$sql | docker exec -i ticketing-postgres psql "-U" $user "-d" $database
if ($LASTEXITCODE -ne 0) { throw "psql failed with exit code $LASTEXITCODE." }

Write-Host ''
Write-Host '--- fee_policies sau khi cap nhat ---'
@'
SELECT "Version", "Status", "FeeType", "PercentageRate", "MinimumFeeMinor", "CurrencyCodesJson" FROM fee_policies ORDER BY "Version";
'@ | docker exec -i ticketing-postgres psql "-U" $user "-d" $database