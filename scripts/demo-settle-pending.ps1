# Settles cac payment attempt PayPal dang Pending bang webhook MO PHONG (loopback).
#
# Vi sao can: luong demo tao don qua POST /api/booking/holds -> /orders, roi goi
# /internal/payments/paypal/simulate-webhook de tien trinh nghiep vu that su chay
# (ApplyVerifiedPaymentSuccessAsync) va phat hien ticket. Day KHONG phai PayPal that:
# khong co buyer approve, khong goi mang ra ngoai.
#
# Yeu cau: Payment:SimulateWebhook:Enabled=true va Payment:SimulateWebhook:Key trong
# production/.env (khong bao gio in key ra log).
#
# Dung: ./scripts/demo-settle-pending.ps1 [-Max 20] [-DryRun]

param(
    [int]$Max = 20,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$envFile = Join-Path $repoRoot 'production/.env'

$compose = @{}
foreach ($line in Get-Content -LiteralPath $envFile) {
    if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
        $v = $Matches[2].Trim()
        if ($v.Length -ge 2 -and (($v.StartsWith('"') -and $v.EndsWith('"')) -or ($v.StartsWith("'") -and $v.EndsWith("'")))) { $v = $v.Substring(1, $v.Length - 2) }
        $compose[$Matches[1]] = $v
    }
}

$database = if ($compose.POSTGRES_DB) { $compose.POSTGRES_DB } else { 'ticketing_dev' }
$dbUser = if ($compose.POSTGRES_USER) { $compose.POSTGRES_USER } else { 'postgres' }
$simKey = $compose['PAYMENT_SIMULATE_WEBHOOK_KEY']
$simEnabled = $compose['PAYMENT_SIMULATE_WEBHOOK_ENABLED']

if ($database -cne 'ticketing_dev') { throw "Refused: '$database' is not ticketing_dev." }
if ($simEnabled -ne 'true') { throw 'PAYMENT_SIMULATE_WEBHOOK_ENABLED != true trong production/.env.' }
if (-not $simKey) { throw 'PAYMENT_SIMULATE_WEBHOOK_KEY rong trong production/.env.' }

$apiBase = 'http://localhost:5000'
$sql = @"
SELECT a."OrderId"::text, a."ProviderReference", a."AmountMinor", a."Currency"
FROM payment_attempts a
WHERE a."Status" = 'Pending' AND a."Provider" = 'PayPal'
ORDER BY a."CreatedAt"
LIMIT $Max;
"@

$rows = ($sql | docker exec -i ticketing-postgres psql "-U" $dbUser "-d" $database "-t" "-A" "-F" "|") -join "`n"
$rows = $rows.Trim()
if (-not $rows) { Write-Host 'Khong co attempt PayPal nao dang Pending.'; exit 0 }

$settled = 0; $failed = 0
foreach ($row in ($rows -split "`n")) {
    $parts = $row.Trim() -split '\|'
    if ($parts.Count -lt 4) { continue }
    $orderId = $parts[0]; $providerRef = $parts[1]; $amount = [long]$parts[2]; $currency = $parts[3]

    if ($DryRun) { Write-Host "dry-run: order=$orderId ref=$providerRef amount=$amount $currency"; continue }

    $body = [ordered]@{
        orderId = $providerRef
        amountMinor = $amount
        currency = $currency
        transactionId = "SIM-DEMO-$orderId"
        attempt = 1
    } | ConvertTo-Json -Depth 6 -Compress
    $file = Join-Path $env:TEMP 'demo-settle.json'
    $body | Set-Content -LiteralPath $file -Encoding utf8 -NoNewline

    $raw = (& curl.exe -s -X POST -H 'Content-Type: application/json' -H "X-Simulated-Webhook-Key: $simKey" --data-binary "@$file" -w "`n%{http_code}" "$apiBase/internal/payments/paypal/simulate-webhook") -join "`n"
    $parts2 = $raw -split "`n"
    $status = [int]$parts2[-1]
    $json = ($parts2[0..($parts2.Length - 2)] -join "`n")

    if ($status -eq 200) { $settled++; Write-Host "  ok order=$orderId $currency $amount" }
    else { $failed++; Write-Host "  fail ($status) order=$orderId :: $($json.Substring(0, [Math]::Min(160, $json.Length)))" }
    Start-Sleep -Milliseconds 250
}

Write-Host ''
Write-Host "settled=$settled failed=$failed"