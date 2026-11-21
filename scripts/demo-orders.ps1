# Tạo đơn demo bằng luồng booking thật (hold → quote → order), không đặt trạng thái bằng SQL.
#
# Vì sao: dashboard organizer cần dữ liệu đơn/vé thật. Mọi đơn ở đây đi qua
# POST /api/booking/holds → GET /quote → POST /api/booking/orders; đơn USD được
# settle qua webhook MÔ PHỎNG (loopback, không phải PayPal thật) để sinh vé.
#
# Lệnh:
#   ./scripts/demo-orders.ps1                 # 45 đơn, 20 đơn USD được settle
#   ./scripts/demo-orders.ps1 -Orders 10 -PaidCount 3
#   ./scripts/demo-orders.ps1 -Check
#
# Không lưu mật khẩu: script tự đặt mật khẩu random trong bộ nhớ để đăng nhập.

param(
    [int]$Orders = 45,
    [int]$PaidCount = 20,
    [string]$CustomerEmail = 'customer.demo@example.test',
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$apiBase = 'http://localhost:5000'
$webBase = 'http://localhost:3000'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$envFile = Join-Path $repoRoot 'production/.env'
$compose = @{}
if (Test-Path -LiteralPath $envFile) {
    foreach ($line in Get-Content -LiteralPath $envFile) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
            $v = $Matches[2].Trim()
            if ($v.Length -ge 2 -and (($v.StartsWith('"') -and $v.EndsWith('"')) -or ($v.StartsWith("'") -and $v.EndsWith("'")))) { $v = $v.Substring(1, $v.Length - 2) }
            $compose[$Matches[1]] = $v
        }
    }
}
$database = if ($compose.POSTGRES_DB) { $compose.POSTGRES_DB } else { 'ticketing_dev' }
$dbUser = if ($compose.POSTGRES_USER) { $compose.POSTGRES_USER } else { 'postgres' }
if ($database -cne 'ticketing_dev') { throw "Refused: '$database' is not ticketing_dev." }

$Jar = Join-Path $env:TEMP 'demo-orders-customer.cookies'
$File = Join-Path $env:TEMP 'demo-orders-body.json'

function Get-Xsrf {
    $line = (Get-Content -LiteralPath $Jar | Select-String -Pattern 'XSRF-TOKEN' | Select-Object -First 1).Line
    if (-not $line) { throw 'CSRF cookie missing.' }
    return [uri]::UnescapeDataString(($line -split "`t")[-1])
}

function New-Session {
    Remove-Item -LiteralPath $Jar -ErrorAction SilentlyContinue
    & curl.exe -s -c $Jar -o NUL "$apiBase/api/v1/session" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'API not reachable.' }
}

function Invoke-Api {
    param([string]$Method, [string]$Path, $Body, [hashtable]$Headers = @{})
    $curlArgs = @('-s', '-b', $Jar, '-c', $Jar, '-X', $Method, '-H', "X-XSRF-TOKEN: $(Get-Xsrf)", '-H', 'Origin: http://localhost:3000')
    foreach ($k in $Headers.Keys) { $curlArgs += @('-H', "$k`: $($Headers[$k])") }
    if ($null -ne $Body) {
        ($Body | ConvertTo-Json -Depth 10 -Compress) | Set-Content -LiteralPath $File -Encoding utf8 -NoNewline
        $curlArgs += @('-H', 'Content-Type: application/json', '--data-binary', "@$File")
    }
    if ($env:DEMO_DEBUG -and $Path -like '*holds*') { Write-Host "DEBUG_POST: $($curlArgs -join ' ') URL=$apiBase$Path" }
    $raw = (& curl.exe @curlArgs -w "`n%{http_code}" "$apiBase$Path") -join "`n"
    $parts = $raw -split "`n"
    $status = [int]$parts[-1]
    $json = ($parts[0..($parts.Length - 2)] -join "`n")
    $parsed = $null
    if ($json) { try { $parsed = $json | ConvertFrom-Json } catch { $parsed = $null } }
    return [pscustomobject]@{ Status = $status; Json = $json; Body = $parsed }
}

function Get-Data($obj) { if ($null -ne $obj -and $null -ne $obj.data) { return $obj.data } return $obj }

function Get-DevScalar([string]$sql) {
    ($sql | docker exec -i ticketing-postgres psql "-U" $dbUser "-d" $database "-t" "-A") -join ''
}

function Login-Customer {
    New-Session
    $password = [guid]::NewGuid().ToString('N') + 'Aa1!'
    $reg = Invoke-Api POST '/api/v1/account/register' ([ordered]@{
            email = $CustomerEmail; password = $password; displayName = 'Khách Demo'; termsVersion = '2026-09-01'
        })
    if ($reg.Status -in 200, 201, 202) {
        Start-Sleep -Milliseconds 600
        $payload = Get-DevScalar "SELECT payload_json FROM outbox_messages WHERE event_type='identity.email_confirmation_requested' AND payload_json::text LIKE '%$CustomerEmail%' ORDER BY occurred_at DESC LIMIT 1;"
        $obj = $payload | ConvertFrom-Json
        $confirm = Invoke-Api POST '/api/v1/account/confirm-email' ([ordered]@{ userId = $obj.userId; token = $obj.token })
        if ($confirm.Status -ne 200) { Write-Host "  (confirm-email bo qua: token khong con hieu luc)" }
    }
    $login = Invoke-Api POST '/api/v1/account/login' ([ordered]@{ email = $CustomerEmail; password = $password; continueUrl = '/' })
    if ($login.Status -ne 200) {
        # Account co the da ton tai tu lan chay truoc -> dat lai mat khau qua forgot-password.
        Write-Host '  (login that bai, dat lai mat khau qua forgot-password)'
        Invoke-Api POST '/api/v1/account/forgot-password' ([ordered]@{ email = $CustomerEmail }) | Out-Null
        Start-Sleep -Milliseconds 800
        $rp = Get-DevScalar "SELECT payload_json FROM outbox_messages WHERE event_type='identity.password_reset_requested' ORDER BY occurred_at DESC LIMIT 1;"
        $robj = $rp | ConvertFrom-Json
        $reset = Invoke-Api POST '/api/v1/account/reset-password' ([ordered]@{ userId = $robj.userId; token = $robj.token; newPassword = $password })
        if ($reset.Status -ne 200) { throw "password reset failed: $($reset.Json)" }
        $login = Invoke-Api POST '/api/v1/account/login' ([ordered]@{ email = $CustomerEmail; password = $password; continueUrl = '/' })
    }
    if ($login.Status -ne 200) { throw "customer login failed: $($login.Json)" }
    & curl.exe -s -L --max-redirs 6 -b $Jar -c $Jar -o NUL "$webBase/auth/login?returnUrl=/" | Out-Null
    $session = Invoke-Api GET '/api/v1/session'
    if (-not $session.Body.data.authenticated) { throw 'Customer session not authenticated.' }
}

if ($Check) {
    Login-Customer
    $orders = Invoke-Api GET '/api/v1/me/orders?page=1&pageSize=5'
    Write-Host "session: $((Invoke-Api GET '/api/v1/session').Body.data.email)"
    Write-Host "orders endpoint status: $($orders.Status)"
    exit 0
}

Login-Customer
Write-Host "logged in: $CustomerEmail"

# Danh sách show: USD để settle (sinh vé), VND để ở PendingPayment.
$shows = Invoke-Api GET '/api/catalog/events?page=1&pageSize=60'
$catalog = @($shows.Body.data.items)
if ($catalog.Count -eq 0) { $catalog = @($shows.Body.data) }
# Chi giu su kien co show dang ban: event Draft khong co availability -> bo qua.
$catalog = @($catalog | Where-Object { $_.shows })
Write-Host "catalog events (co show): $($catalog.Count)"
Write-Host "catalog events: $($catalog.Count)"
$dbg = (Invoke-Api GET '/api/v1/session').Body.data
Write-Host "pre-loop session: auth=$($dbg.authenticated) strength=$($dbg.authStrength) email=$($dbg.email)"

$created = 0; $paid = 0; $failed = 0
$paidTarget = [Math]::Min($PaidCount, $Orders)
$orderId = 0

while ($created -lt $Orders) {
    if ($orderId -ge $Orders * 12) { throw "Too many attempts ($orderId), created=$created failed=$failed"; }
    $orderId++
    # Chọn sự kiện ngẫu nhiên thay vì vòng tuần tự: mỗi user rơi vào các sự kiện/BTC
    # khác nhau, đơn không dồn vào một chỗ như cách đánh số thứ tự trước đây.
    $event = $catalog[(Get-Random -Minimum 0 -Maximum $catalog.Count)]
    $showId = $null
    if ($event.shows) { $showId = @($event.shows)[0].id }
    if (-not $showId) { continue }

    $avail = Invoke-Api GET "/api/inventory/shows/$showId/availability"
    if ($avail.Status -ne 200) { $failed++; continue }

    $bucket = @($avail.Body.buckets) | Where-Object { $_.available -ge 1 } | Select-Object -First 1
    # Ghế chỉ trả `status` (0 = Available) + `activeHoldId`, không có cờ available/held.
    $seat = @($avail.Body.seats) | Where-Object { $_.status -eq 0 -and -not $_.activeHoldId } | Select-Object -First 1
    $body = $null
    if ($bucket) {
        $body = [ordered]@{ showId = $showId; seats = @(); gaItems = @([ordered]@{ bucketId = $bucket.id; quantity = 1 }) }
    }
    elseif ($seat) {
        $body = [ordered]@{ showId = $showId; seats = @([ordered]@{ inventoryUnitId = $seat.id }); gaItems = @() }
    }
    else { $failed++; continue }

    $key = [guid]::NewGuid().ToString()
    $hold = $null
    # API co rate limit (429) -> thu lai voi backoff thay vi bo cuoc.
    for ($try = 1; $try -le 10; $try++) {
        $hold = Invoke-Api POST '/api/booking/holds' $body ([ordered]@{ 'Idempotency-Key' = $key })
        if ($hold.Status -in 200, 201) { break }
        if ($hold.Body.errorCode -eq 'ACTIVE_HOLD_EXISTS' -and $hold.Body.existingHoldId) {
            Invoke-Api DELETE "/api/booking/holds/$($hold.Body.existingHoldId)" | Out-Null
            Start-Sleep -Milliseconds 500
            continue
        }
        if ($hold.Body.errorCode -eq 'PENDING_ORDER_EXISTS' -and $hold.Body.existingOrderId) {
            Invoke-Api POST "/api/booking/orders/$($hold.Body.existingOrderId)/cancel" ([ordered]@{ reason = 'Demo reset' }) | Out-Null
            Start-Sleep -Milliseconds 600
            continue
        }
        if ($hold.Status -eq 429) { Start-Sleep -Seconds 8; continue }
        break
    }
    if ($hold.Status -notin 200, 201) { $failed++; Write-Host "  hold failed ($($hold.Status)): $($hold.Json)"; continue }
    Start-Sleep -Milliseconds 1200
    $holdId = (Get-Data $hold.Body).holdId

    $quote = Invoke-Api GET "/api/booking/holds/$holdId/quote"
    if ($quote.Status -ne 200) { $failed++; continue }
    $q = Get-Data $quote.Body

    $order = Invoke-Api POST '/api/booking/orders' ([ordered]@{
            holdId = $holdId
            buyer = [ordered]@{ fullName = 'Khách Demo'; email = $CustomerEmail; phone = '0900000001' }
            termsAccepted = $true
            termsVersion = '2026-09-01'
            acceptedTotal = $q.buyerTotalMinor
            acceptedFeePolicyVersion = $q.feePolicyVersion
            acceptedCurrency = $q.currency
        }) ([ordered]@{ 'Idempotency-Key' = [guid]::NewGuid().ToString() })
    if ($order.Status -notin 200, 201) { $failed++; Write-Host "  order failed ($($order.Status)): $($order.Json)"; continue }
    $created++
    $orderBody = Get-Data $order.Body
    $newOrderId = if ($orderBody.id) { $orderBody.id } else { $orderBody.orderId }

    if ($created -le $paidTarget -and $q.currency -eq 'USD') {
        $attempt = Invoke-Api POST '/api/payments/paypal/attempts' ([ordered]@{ orderId = $newOrderId }) ([ordered]@{ 'Idempotency-Key' = ([guid]::NewGuid().ToString()) })
        if ($attempt.Status -notin 200, 201) { Write-Host "  paypal attempt failed ($($attempt.Status)): $($attempt.Json)" }
        if ($attempt.Status -in 200, 201) {
            $settle = Invoke-Api POST '/internal/payments/paypal/simulate-webhook' ([ordered]@{
                    providerReference = (Get-Data $attempt.Body).providerReference
                    transactionId = "SIM-DEMO-$orderId"
                    amountMinor = $q.buyerTotalMinor
                    currency = $q.currency
                    verified = $true
                })
            if ((Get-Data $settle.Body).outcome -eq 'Settled') { $paid++ }
        }
    }
    Write-Host ("  order {0,2}: {1} {2} {3} minor ({4})" -f $created, $q.currency, $q.buyerTotalMinor, $newOrderId, $event.title)
    Start-Sleep -Milliseconds 400
}

Write-Host ''
Write-Host "created=$created settled=$paid failed=$failed"
Write-Host '--- Đơn theo trạng thái ---'
Get-DevScalar 'SELECT count(*) AS orders FROM orders;'
