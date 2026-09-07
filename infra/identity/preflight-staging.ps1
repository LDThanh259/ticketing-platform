<#
.SYNOPSIS
    Preflight cho canary/cutover IDENTITY-MIG-015 (checklist runbook 06 §12, bước 1).

.DESCRIPTION
    Kiểm tra tiền điều kiện KHÔNG cần chạy hệ thống: biến môi trường issuer/cert/DP,
    file/dir tồn tại, DB TCP reachable (optional -DontCheckDb). Không ghi/đổi gì.
    Exit code != 0 khi thiếu điều kiện critical → dừng trước deploy.

    Chạy trên máy/staging có sẵn secret (chạy ở nơi có thể đọc cert/mount).
#>
[CmdletBinding()]
param(
    [switch]$DontCheckDb
)

$ErrorActionPreference = 'Continue'
$fail = 0

function Test-Req([string]$Name, [bool]$Ok, [string]$Detail = '') {
    if ($Ok) { Write-Host "[PASS] $Name" -ForegroundColor Green }
    else { Write-Host "[FAIL] $Name $Detail" -ForegroundColor Red; $script:fail++ }
}

$issuer = $env:AuthServer__Issuer
Test-Req 'AuthServer__Issuer set' ([bool]$issuer) '(required)'
if ($issuer) {
    $uriOk = [Uri]::TryCreate($issuer, [UriKind]::Absolute, [ref]$null)
    Test-Req 'AuthServer__Issuer absolute HTTPS' ($uriOk -and $issuer -like 'https://*') $issuer
}

$signing = $env:AuthServer__SigningCertificatePath
Test-Req 'AuthServer__SigningCertificatePath set' ([bool]$signing) '(required)'
if ($signing) { Test-Req 'Signing certificate file exists' (Test-Path $signing) $signing }

$prev = $env:AuthServer__PreviousSigningCertificatePath
if ($prev) { Test-Req 'Previous signing certificate file exists (rotation)' (Test-Path $prev) $prev }
else { Write-Host '[INFO] PreviousSigningCertificatePath not set (single-key mode)' -ForegroundColor Yellow }

$dp = $env:AuthServer__DataProtectionKeyPath
Test-Req 'AuthServer__DataProtectionKeyPath set' ([bool]$dp) '(required outside Development)'
if ($dp) { Test-Req 'Data Protection key directory exists (shared volume)' (Test-Path $dp -PathType Container) $dp }

$bm = $env:AuthServer__BearerMode
Test-Req 'AuthServer:BearerMode set (Keycloak|Dual|OpenIddict)' ([bool]$bm) '(canary dùng Dual)'
if ($bm) { Write-Host "[INFO] BearerMode=$bm" -ForegroundColor Yellow }

if (-not $DontCheckDb) {
    $cs = $env:ConnectionStrings__Postgres
    $port = if ($cs -match 'Port=(\d+)') { $Matches[1] } else { '5432' }
    $hostPart = if ($cs -match 'Host=([^;]+)') { $Matches[1].Trim() } else { 'localhost' }
    $reachable = Test-NetConnection -ComputerName $hostPart -Port $port -InformationLevel Quiet -WarningAction SilentlyContinue
    Test-Req "Postgres TCP reachable ($hostPart`:$port)" $reachable '(set ConnectionStrings__Postgres hoặc -DontCheckDb)'
}

Write-Host ''
if ($fail -gt 0) {
    Write-Host "Preflight FAILED: $fail item(s) thiếu. Xem checklist runbook 06 §12." -ForegroundColor Red
    exit 1
}
Write-Host 'Preflight OK — có thể tiếp tục checklist §12 (deploy image digest...).' -ForegroundColor Green
exit 0
