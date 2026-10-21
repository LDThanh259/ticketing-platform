<#
.SYNOPSIS
Rehearses API/SPA rollback and roll-forward against one Postgres database.

.DESCRIPTION
Builds a baseline image from BaselineRef and a candidate image from the current
working tree. The same database volume is reused across four phases:
  1. baseline deploy + smoke
  2. candidate deploy + smoke + verify backward-compatible migration
  3. rollback to baseline + smoke
  4. roll-forward to candidate + smoke

The candidate must contain only backward-compatible migrations. Baseline code
must keep running after those migrations have already been applied.

.PARAMETER BaselineRef
Git ref containing the previous release. Defaults to HEAD~1.

.PARAMETER ApiPort
Host port for the API container. Defaults to 18080.

.PARAMETER WebPort
Host port for the SPA container. Defaults to 18081.

.PARAMETER KeepEnvironment
Keep the temporary Docker network, volume, images, and build context for debugging.

.EXAMPLE
.\scripts\rehearse-rollback.ps1
#>
[CmdletBinding()]
param(
    [string]$BaselineRef = "HEAD~1",
    [int]$ApiPort = 18080,
    [int]$WebPort = 18081,
    [switch]$KeepEnvironment
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runId = [guid]::NewGuid().ToString('N').Substring(0, 8)
$network = "ticketing-rehearsal-$runId"
$volume = "ticketing-rehearsal-pgdata-$runId"
$pg = "ticketing-rehearsal-pg-$runId"
$backend = "ticketing-rehearsal-api-$runId"
$frontend = "ticketing-rehearsal-spa-$runId"
$baselineBackend = "ticketing-rehearsal-api:baseline-$runId"
$baselineFrontend = "ticketing-rehearsal-spa:baseline-$runId"
$candidateBackend = "ticketing-rehearsal-api:candidate-$runId"
$candidateFrontend = "ticketing-rehearsal-spa:candidate-$runId"
$buildRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ticketing-rollback-build-$runId")
$baselineContext = Join-Path $buildRoot 'baseline'
$archivePath = Join-Path $buildRoot 'baseline.tar'

function Invoke-Docker {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "docker $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

function Invoke-Smoke {
    param([string]$Phase)

    $env:SMOKE_BASE_URL = "http://localhost:$WebPort"
    $env:SMOKE_API_URL = "http://localhost:$ApiPort"
    $env:SMOKE_RELEASE_ID = "rollback-$Phase"
    $env:SMOKE_TIMEOUT_MS = '120000'

    Write-Host "[rehearsal] Running smoke for $Phase"
    & node (Join-Path $repoRoot 'scripts\smoke.mjs')
    if ($LASTEXITCODE -ne 0) {
        throw "Smoke failed during $Phase"
    }
}

function Start-Application {
    param([string]$BackendImage, [string]$FrontendImage)

    $corsOrigin = "http://localhost:$WebPort"
    Invoke-Docker run --detach --name $backend --network $network --network-alias backend --publish "${ApiPort}:8080" `
        --env ASPNETCORE_URLS=http://+:8080 `
        --env "ConnectionStrings__Postgres=Host=postgres;Port=5432;Database=ticketing;Username=ticketing;Password=ticketing" `
        --env Migrations__ApplyOnStartup=true `
        --env "Cors__AllowedOrigins__0=$corsOrigin" `
        --env Outbox__Enabled=false `
        --env Jwt__Authority=http://keycloak:8080/realms/ticket-dev `
        --env Jwt__Audience=ticketing-api `
        --env Jwt__RequireHttpsMetadata=false `
        $BackendImage | Out-Null

    Invoke-Docker run --detach --name $frontend --network $network --publish "${WebPort}:80" $FrontendImage | Out-Null
}

function Stop-Application {
    Invoke-Docker rm --force $frontend | Out-Null
    Invoke-Docker rm --force $backend | Out-Null
}

function Assert-CandidateMigration {
    $migration = (& docker exec $pg psql --username ticketing --dbname ticketing --tuples-only --no-align --command 'SELECT count(*) FROM public."__EFMigrationsHistory" WHERE "MigrationId" = ''20261021144553_OpenIddictTokenTypeMaxLength150'';').Trim()
    if ($migration -ne '1') {
        throw "OpenIddictTokenTypeMaxLength150 was not recorded in __EFMigrationsHistory: '$migration'"
    }

    $columnLength = (& docker exec $pg psql --username ticketing --dbname ticketing --tuples-only --no-align --command "SELECT character_maximum_length FROM information_schema.columns WHERE table_schema = 'auth' AND table_name = 'openiddict_tokens' AND column_name = 'Type';").Trim()
    if ($columnLength -ne '150') {
        throw "auth.openiddict_tokens.Type length is '$columnLength' after candidate deploy; expected 150"
    }

    Write-Host '[rehearsal] Verified auth migration history and openiddict_tokens.Type varchar(150)'
}

try {
    New-Item -ItemType Directory -Path $baselineContext -Force | Out-Null

    Write-Host "[rehearsal] Building baseline from $BaselineRef"
    & git -C $repoRoot archive --format=tar -o $archivePath $BaselineRef production/backend production/frontend
    if ($LASTEXITCODE -ne 0) { throw 'git archive failed for baseline' }
    & tar.exe -xf $archivePath -C $baselineContext
    if ($LASTEXITCODE -ne 0) { throw 'tar extraction failed for baseline' }

    Invoke-Docker build --file (Join-Path $repoRoot 'production\backend\Dockerfile') --tag $baselineBackend $baselineContext
    Invoke-Docker build --file (Join-Path $repoRoot 'production\frontend\Dockerfile') --tag $baselineFrontend $baselineContext

    Write-Host '[rehearsal] Building candidate from current working tree'
    Invoke-Docker build --file (Join-Path $repoRoot 'production\backend\Dockerfile') --tag $candidateBackend $repoRoot
    Invoke-Docker build --file (Join-Path $repoRoot 'production\frontend\Dockerfile') --tag $candidateFrontend $repoRoot

    Write-Host '[rehearsal] Starting isolated PostgreSQL'
    Invoke-Docker network create $network
    Invoke-Docker run --detach --name $pg --network $network --network-alias postgres `
        --env POSTGRES_DB=ticketing `
        --env POSTGRES_USER=ticketing `
        --env POSTGRES_PASSWORD=ticketing `
        --volume "${volume}:/var/lib/postgresql/data" `
        postgres:16-alpine | Out-Null

    $postgresReady = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        & docker exec $pg pg_isready --username ticketing --dbname ticketing *> $null
        if ($LASTEXITCODE -eq 0) {
            $postgresReady = $true
            break
        }
        Start-Sleep -Seconds 2
    }
    if (-not $postgresReady) { throw 'PostgreSQL did not become ready' }

    Write-Host '[rehearsal] Phase 1: baseline deploy'
    Start-Application -BackendImage $baselineBackend -FrontendImage $baselineFrontend
    Invoke-Smoke 'baseline'
    Stop-Application

    Write-Host '[rehearsal] Phase 2: candidate deploy'
    Start-Application -BackendImage $candidateBackend -FrontendImage $candidateFrontend
    Invoke-Smoke 'candidate'
    Assert-CandidateMigration
    Stop-Application

    Write-Host '[rehearsal] Phase 3: rollback to baseline'
    Start-Application -BackendImage $baselineBackend -FrontendImage $baselineFrontend
    Invoke-Smoke 'rollback'
    Stop-Application

    Write-Host '[rehearsal] Phase 4: roll-forward to candidate'
    Start-Application -BackendImage $candidateBackend -FrontendImage $candidateFrontend
    Invoke-Smoke 'roll-forward'
    Stop-Application

    Write-Host '[rehearsal] PASS: baseline -> candidate -> baseline -> candidate with one database volume'
}
finally {
    if ($KeepEnvironment) {
        Write-Host "[rehearsal] Keeping environment for debugging (network=$network, volume=$volume)"
    }
    else {
        & docker rm --force $frontend *> $null
        & docker rm --force $backend *> $null
        & docker rm --force $pg *> $null
        & docker network rm $network *> $null
        & docker volume rm $volume *> $null
        & docker image rm $baselineBackend $baselineFrontend $candidateBackend $candidateFrontend *> $null
        Remove-Item -Recurse -Force $buildRoot -ErrorAction SilentlyContinue
    }
}
