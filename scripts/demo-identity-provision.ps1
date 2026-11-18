# Provision 3 organizations demo + 9 accounts (owner / organizer / staff) for local.
#
# Everything here goes through the real Identity API
# (/api/v1/identity/organizations, /api/v1/orgs/{orgId}/members, ...), never SQL
# inserts into identity.*. The script only READS two things from Postgres: the
# confirmation / password-reset token from the outbox (that is the local email
# mechanism) and role ids from identity.roles.
#
# Properties:
#   - Obtains admin access through the normal forgot-password -> outbox token ->
#     reset-password flow, using a random password generated in memory (never
#     written to the repo, never printed).
#   - Idempotent: re-running does not duplicate orgs/accounts/memberships/roles.
#   - Refuses any database other than ticketing_dev.
#
# Vietnamese display names live in demo-identity-data.json (UTF-8) so this script
# stays pure ASCII and parses under Windows PowerShell 5.1 as well as pwsh 7.
#
# Usage:
#   ./scripts/demo-identity-provision.ps1
#   ./scripts/demo-identity-provision.ps1 -Check    # only list orgs + demo accounts
#
# Result per org: 1 owner (auto member + org_owner role at creation time),
# 1 organizer (role `organizer`), 1 staff (role `org_staff`).

param(
    [switch]$Check,
    [string]$AdminEmail = 'admin1@example.com',
    [string]$DataFile
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $DataFile) { $DataFile = Join-Path $PSScriptRoot 'demo-identity-data.json' }
if (-not (Test-Path -LiteralPath $DataFile)) { throw "Data file not found: $DataFile" }

$apiBase = 'http://localhost:5000'
$webBase = 'http://localhost:3000'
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
$database = if ($composeValues.POSTGRES_DB) { $composeValues.POSTGRES_DB } else { 'ticketing_dev' }
$dbUser = if ($composeValues.POSTGRES_USER) { $composeValues.POSTGRES_USER } else { 'postgres' }
if ($database -cne 'ticketing_dev') {
    throw "Refused: database '$database' is not the local Compose database ticketing_dev."
}

$data = (Get-Content -LiteralPath $DataFile -Raw -Encoding UTF8 | ConvertFrom-Json)
$Orgs = $data.orgs
$Accounts = $data.accounts

$Jar = Join-Path $env:TEMP 'demo-identity-admin.cookies'
$BodyFile = Join-Path $env:TEMP 'demo-identity-body.json'
$RoleNames = @{ owner = 'org_owner'; organizer = 'organizer'; staff = 'org_staff' }

function Get-Xsrf {
    $line = (Get-Content -LiteralPath $Jar | Select-String -Pattern 'XSRF-TOKEN' | Select-Object -First 1).Line
    if (-not $line) { throw 'CSRF cookie missing - call New-Session first.' }
    return [uri]::UnescapeDataString(($line -split "`t")[-1])
}

function New-Session {
    Remove-Item -LiteralPath $Jar -ErrorAction SilentlyContinue
    & curl.exe -s -c $Jar -o NUL "$apiBase/api/v1/session" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot reach API /api/v1/session.' }
}

function Invoke-Api {
    param([string]$Method, [string]$Path, $Body)
    $curlArgs = @('-s', '-b', $Jar, '-c', $Jar, '-X', $Method,
        '-H', "X-XSRF-TOKEN: $(Get-Xsrf)", '-H', 'Origin: http://localhost:3000')
    if ($null -ne $Body) {
        ($Body | ConvertTo-Json -Depth 8 -Compress) | Set-Content -LiteralPath $BodyFile -Encoding utf8 -NoNewline
        $curlArgs += @('-H', 'Content-Type: application/json', '--data-binary', "@$BodyFile")
    }
    $raw = (& curl.exe @curlArgs -w "`n%{http_code}" "$apiBase$Path") -join "`n"
    $parts = $raw -split "`n"
    $status = [int]$parts[-1]
    $json = ($parts[0..($parts.Length - 2)] -join "`n")
    $parsed = $null
    if ($json) { try { $parsed = $json | ConvertFrom-Json } catch { $parsed = $null } }
    return [pscustomobject]@{ Status = $status; Json = $json; Body = $parsed }
}

function Get-DevScalar([string]$sql) {
    $out = ($sql | docker exec -i ticketing-postgres psql "-U" $dbUser "-d" $database "-t" "-A") -join ''
    return $out.Trim()
}

function Get-UserByEmail([string]$email) {
    $res = Invoke-Api GET '/api/v1/identity/users'
    if ($res.Status -ne 200) { throw "Cannot list users (status $($res.Status))." }
    return $res.Body.data | Where-Object { $_.email -eq $email } | Select-Object -First 1
}

function Register-And-Confirm {
    param([string]$Email, [string]$Name, [string]$Password)

    $existing = Get-UserByEmail $Email
    if ($existing) { return $existing.id }

    $reg = Invoke-Api POST '/api/v1/account/register' ([ordered]@{
            email = $Email; password = $Password; displayName = $Name; termsVersion = '2026-09-01'
        })
    if ($reg.Status -notin 200, 201, 202) { throw "Register $Email failed: $($reg.Json)" }

    Start-Sleep -Milliseconds 600
    $payload = Get-DevScalar "SELECT payload_json FROM outbox_messages WHERE event_type = 'identity.email_confirmation_requested' AND payload_json::text LIKE '%$Email%' ORDER BY occurred_at DESC LIMIT 1;"
    if (-not $payload) { throw "No confirmation outbox payload for $Email." }
    $payloadObj = $payload | ConvertFrom-Json

    $confirm = Invoke-Api POST '/api/v1/account/confirm-email' ([ordered]@{
            userId = $payloadObj.userId; token = $payloadObj.token
        })
    if ($confirm.Status -ne 200) { throw "confirm-email for $Email failed: $($confirm.Json)" }

    return $payloadObj.userId
}

# ------------------------------------------------------------------ 0. -Check
if ($Check) {
    New-Session
    Write-Host '--- Organizations ---'
    (& curl.exe -s -b $Jar "$apiBase/api/v1/identity/organizations" | ConvertFrom-Json).data |
        Format-Table displayName, status, slug -AutoSize | Out-String | Write-Host
    Write-Host '--- Demo accounts ---'
    foreach ($a in $Accounts) {
        $u = Get-UserByEmail $a.email
        if ($u) { Write-Host ("  {0,-24} {1,-10} {2}" -f $a.email, $a.role, $u.id) }
        else { Write-Host ("  {0,-24} {1,-10} (missing)" -f $a.email, $a.role) }
    }
    exit 0
}

# ------------------------------------------------------- 1. Admin via reset flow
New-Session
$adminPassword = [guid]::NewGuid().ToString('N') + 'Aa1!'
$reset = Invoke-Api POST '/api/v1/account/forgot-password' ([ordered]@{ email = $AdminEmail })
if ($reset.Status -notin 200, 202) { throw "forgot-password failed: $($reset.Json)" }
Start-Sleep -Milliseconds 600
$resetPayload = Get-DevScalar "SELECT payload_json FROM outbox_messages WHERE event_type = 'identity.password_reset_requested' AND payload_json::text LIKE '%$AdminEmail%' ORDER BY occurred_at DESC LIMIT 1;"
if (-not $resetPayload) { throw 'No password-reset outbox payload.' }
$resetObj = $resetPayload | ConvertFrom-Json
$set = Invoke-Api POST '/api/v1/account/reset-password' ([ordered]@{
        userId = $resetObj.userId; token = $resetObj.token; newPassword = $adminPassword
    })
if ($set.Status -ne 200) { throw "reset-password failed: $($set.Json)" }

$login = Invoke-Api POST '/api/v1/account/login' ([ordered]@{
        email = $AdminEmail; password = $adminPassword; continueUrl = '/'
    })
if ($login.Status -ne 200) { throw "admin login failed: $($login.Json)" }
& curl.exe -s -L --max-redirs 6 -b $Jar -c $Jar -o NUL "$webBase/auth/login?returnUrl=/" | Out-Null
$session = Invoke-Api GET '/api/v1/session'
if (-not $session.Body.data.authenticated) { throw 'Admin session is not authenticated after OIDC.' }
if ($session.Body.data.roles -notcontains 'admin') { throw "Account $AdminEmail has no admin role." }
Write-Host "Admin session: $($session.Body.data.email) roles=$($session.Body.data.roles -join ',')"

# ------------------------------------------------------------------ 2. Role ids
$roleIds = @{}
foreach ($roleName in ($RoleNames.Values | Select-Object -Unique)) {
    $id = Get-DevScalar "SELECT id FROM identity.roles WHERE name = '$roleName' AND scope = 'organization';"
    if (-not $id) { throw "Role '$roleName' not found - run the Identity seeder first." }
    $roleIds[$roleName] = $id
}

# ----------------------------------------------------------------- 3. Accounts
$password = [guid]::NewGuid().ToString('N') + 'Aa1!'
$userIds = @{}
foreach ($a in $Accounts) {
    $userId = Register-And-Confirm -Email $a.email -Name $a.name -Password $password
    if (-not $userId) { throw "Cannot resolve user id for $($a.email)." }
    $userIds[$a.email] = $userId
    Write-Host "account ok: $($a.email) ($($a.role))"
}

# ------------------------------------------------------------ 4. Organizations
$orgByKey = @{}
$existingOrgs = Invoke-Api GET '/api/v1/identity/organizations'
foreach ($org in $Orgs) {
    $ownerEmail = ($Accounts | Where-Object { $_.key -eq $org.key -and $_.role -eq 'owner' } | Select-Object -First 1).email
    $found = $existingOrgs.Body.data | Where-Object { $_.slug -eq $org.slug } | Select-Object -First 1
    if ($found) {
        $orgByKey[$org.key] = $found.id
        Write-Host "org exists: $($org.slug) ($($found.id))"
        continue
    }
    $created = Invoke-Api POST '/api/v1/identity/organizations' ([ordered]@{
            legalName = $org.legal; displayName = $org.display; slug = $org.slug; ownerUserId = $userIds[$ownerEmail]
        })
    if ($created.Status -ne 201) { throw "Create org '$($org.slug)' failed: $($created.Json)" }
    $orgByKey[$org.key] = $created.Body.data.id
    Write-Host "org created: $($org.slug) ($($created.Body.data.id)) owner=$ownerEmail"
}

# ------------------------------------------- 5. Members + roles (organizer/staff)
foreach ($a in $Accounts) {
    if ($a.role -eq 'owner') { continue }   # owner is already member + org_owner from creation
    $orgId = $orgByKey[$a.key]
    $userId = $userIds[$a.email]

    $members = Invoke-Api GET "/api/v1/orgs/$orgId/members"
    $isMember = $members.Body.data | Where-Object { $_.userId -eq $userId -and $_.status -eq 'active' }
    if (-not $isMember) {
        $add = Invoke-Api POST "/api/v1/orgs/$orgId/members" ([ordered]@{ userId = $userId; status = 'active' })
        if ($add.Status -ne 200) { throw "Add member $($a.email) failed: $($add.Json)" }
    }

    $roleId = $roleIds[$RoleNames[$a.role]]
    $roles = Invoke-Api GET "/api/v1/orgs/$orgId/members/$userId/roles"
    $hasRole = $roles.Body.data | Where-Object { $_.roleId -eq $roleId }
    if (-not $hasRole) {
        $assign = Invoke-Api POST "/api/v1/orgs/$orgId/members/$userId/roles" ([ordered]@{
                roleId = $roleId; orgId = $orgId
            })
        if ($assign.Status -ne 200) { throw "Assign role $($RoleNames[$a.role]) for $($a.email) failed: $($assign.Json)" }
    }
    Write-Host "member ok: $($a.email) -> org $($a.key) role=$($RoleNames[$a.role])"
}

Write-Host ''
Write-Host '--- Summary ---'
foreach ($org in $Orgs) {
    $orgId = $orgByKey[$org.key]
    $members = (Invoke-Api GET "/api/v1/orgs/$orgId/members").Body.data
    Write-Host ("  {0} | {1} | {2}" -f $org.display, $org.legal, $orgId)
    foreach ($m in $members) {
        $email = ($Accounts | Where-Object { $userIds[$_.email] -eq $m.userId } | Select-Object -First 1).email
        if (-not $email) { $email = $m.userId }
        $names = @()
        foreach ($r in (Invoke-Api GET "/api/v1/orgs/$orgId/members/$($m.userId)/roles").Body.data) {
            $hit = $RoleNames.GetEnumerator() | Where-Object { $roleIds[$_.Value] -eq $r.roleId } | Select-Object -First 1
            if ($hit) { $names += $hit.Key }
        }
        Write-Host ("    {0,-24} {1}" -f $email, (($names | Sort-Object -Unique) -join ','))
    }
}