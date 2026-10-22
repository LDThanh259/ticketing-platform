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
$runId = [guid]::NewGuid().ToString('N')
$ownerLabel = "io.ticketing-platform.rollback-rehearsal=$runId"
$network = "ticketing-rehearsal-$runId"
$volume = "ticketing-rehearsal-pgdata-$runId"
$qrVolume = "ticketing-rehearsal-qrkeys-$runId"
$pg = "ticketing-rehearsal-pg-$runId"
$qrKeyInitContainer = "ticketing-rehearsal-qrkey-init-$runId"
$backend = "ticketing-rehearsal-api-$runId"
$frontend = "ticketing-rehearsal-spa-$runId"
$baselineBackend = "ticketing-rehearsal-api:baseline-$runId"
$baselineFrontend = "ticketing-rehearsal-spa:baseline-$runId"
$candidateBackend = "ticketing-rehearsal-api:candidate-$runId"
$candidateFrontend = "ticketing-rehearsal-spa:candidate-$runId"
$qrKeyInitImage = "ticketing-rehearsal-qrkey-init:$runId"
$buildRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ticketing-rollback-build-$runId")
$baselineContext = Join-Path $buildRoot 'baseline'
$archivePath = Join-Path $buildRoot 'baseline.tar'
$dockerReady = $false

function Invoke-Docker {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "docker $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

function Remove-OwnedDockerResources {
    param(
        [Parameter(Mandatory)][string[]] $ListArguments,
        [Parameter(Mandatory)][string[]] $RemoveArguments
    )

    $ids = @(& docker @ListArguments --filter "label=$ownerLabel")
    if ($LASTEXITCODE -ne 0) {
        throw "docker $($ListArguments -join ' ') failed while finding rehearsal resources (exit code $LASTEXITCODE)"
    }
    if ($ids.Count -eq 0) { return }

    & docker @RemoveArguments $ids
    if ($LASTEXITCODE -ne 0) {
        throw "docker $($RemoveArguments -join ' ') failed while cleaning rehearsal resources (exit code $LASTEXITCODE)"
    }
}

function Invoke-Smoke {
    param([string]$Phase, [string]$ExpectedGitSha)

    $names = @('SMOKE_BASE_URL', 'SMOKE_API_URL', 'SMOKE_RELEASE_ID', 'SMOKE_TIMEOUT_MS', 'SMOKE_EXPECTED_GIT_SHA')
    $previous = @{}
    foreach ($name in $names) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    }

    try {
        $env:SMOKE_BASE_URL = "http://localhost:$WebPort"
        $env:SMOKE_API_URL = "http://localhost:$ApiPort"
        $env:SMOKE_RELEASE_ID = "rollback-$Phase"
        $env:SMOKE_TIMEOUT_MS = '300000'
        $env:SMOKE_EXPECTED_GIT_SHA = $ExpectedGitSha

        Write-Host "[rehearsal] Running smoke for $Phase (expected SHA=$ExpectedGitSha)"
        & node (Join-Path $repoRoot 'scripts\smoke.mjs')
        if ($LASTEXITCODE -ne 0) {
            throw "Smoke failed during $Phase (exit code $LASTEXITCODE)"
        }
        Write-Host "[rehearsal] Smoke $Phase PASS (exit 0)"
    } finally {
        foreach ($name in $names) {
            [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
        }
    }
}

function Start-Application {
    param([string]$BackendImage, [string]$FrontendImage)

    $corsOrigin = "http://localhost:$WebPort"
    Invoke-Docker run --detach --name $backend --label $ownerLabel --network $network `
        --network-alias backend --network-alias admission-api-proxy --publish "127.0.0.1:${ApiPort}:8080" `
        --env ASPNETCORE_URLS=http://+:8080 `
        --env ASPNETCORE_ENVIRONMENT=Development `
        --env Deployment__Tier=development `
        --env "ConnectionStrings__Postgres=Host=postgres;Port=5432;Database=ticketing;Username=ticketing;Password=ticketing" `
        --env Migrations__ApplyOnStartup=true `
        --env "AuthServer__Issuer=http://localhost:$ApiPort/" `
        --env AuthServer__InternalIssuer=http://backend:8080/ `
        --env "AuthServer__AllowedRedirectUris__0=$corsOrigin/auth/callback" `
        --env "Cors__AllowedOrigins__0=$corsOrigin" `
        --env Outbox__Enabled=true `
        --env Outbox__DemoEvents__Enabled=false `
        --env RabbitMq__Enabled=false `
        --env Ticketing__Qr__Issuer=urn:ticketing-platform:qr:rehearsal `
        --env Ticketing__Qr__Audience=urn:ticketing-platform:admission:rehearsal `
        --env Ticketing__Qr__Keys__0__Kid=task6-rehearsal `
        --env Ticketing__Qr__Keys__0__PrivateKeyFile=/run/secrets/ticketing_qr_private_key `
        --env Ticketing__Qr__Keys__0__Status=Active `
        --env Admission__Qr__Issuer=urn:ticketing-platform:qr:rehearsal `
        --env Admission__Qr__Audience=urn:ticketing-platform:admission:rehearsal `
        --volume "${qrVolume}:/run/secrets:ro" `
        $BackendImage | Out-Null

    Invoke-Docker run --detach --name $frontend --label $ownerLabel --network $network `
        --publish "127.0.0.1:${WebPort}:80" $FrontendImage | Out-Null
}

function Stop-Application {
    Invoke-Docker rm --force $frontend | Out-Null
    Invoke-Docker rm --force $backend | Out-Null
}

function Assert-CandidateMigration {
    $migration = (Invoke-Docker exec $pg psql --username ticketing --dbname ticketing --tuples-only --no-align --command 'SELECT count(*) FROM public."__EFMigrationsHistory" WHERE "MigrationId" = ''20261021144553_OpenIddictTokenTypeMaxLength150'';').Trim()
    if ($migration -ne '1') {
        throw "OpenIddictTokenTypeMaxLength150 was not recorded in __EFMigrationsHistory: '$migration'"
    }

    $columnLength = (Invoke-Docker exec $pg psql --username ticketing --dbname ticketing --tuples-only --no-align --command "SELECT character_maximum_length FROM information_schema.columns WHERE table_schema = 'auth' AND table_name = 'openiddict_tokens' AND column_name = 'Type';").Trim()
    if ($columnLength -ne '150') {
        throw "auth.openiddict_tokens.Type length is '$columnLength' after candidate deploy; expected 150"
    }

    Write-Host '[rehearsal] Verified auth migration history and openiddict_tokens.Type varchar(150)'
}

try {
    if ($ApiPort -lt 1 -or $ApiPort -gt 65535 -or $WebPort -lt 1 -or $WebPort -gt 65535 -or $ApiPort -eq $WebPort) {
        throw 'ApiPort and WebPort must be distinct TCP ports between 1 and 65535.'
    }

    New-Item -ItemType Directory -Path $baselineContext -Force | Out-Null

    $baselineSha = (& git -C $repoRoot rev-parse --verify "$($BaselineRef)^{commit}")
    if ($LASTEXITCODE -ne 0) { throw "git rev-parse failed for baseline ref '$BaselineRef' (exit code $LASTEXITCODE)" }
    $baselineSha = $baselineSha.Trim()
    $candidateSha = (& git -C $repoRoot rev-parse --verify 'HEAD')
    if ($LASTEXITCODE -ne 0) { throw "git rev-parse failed for candidate HEAD (exit code $LASTEXITCODE)" }
    $candidateSha = $candidateSha.Trim()

    $dockerVersion = Invoke-Docker version --format '{{.Server.Version}}'
    $dockerReady = $true
    Write-Host "[rehearsal] Docker server $dockerVersion; run id=$runId"

    Write-Host "[rehearsal] Building baseline from $baselineSha (ref $BaselineRef)"
    & git -C $repoRoot archive --format=tar -o $archivePath $baselineSha production/backend production/frontend
    if ($LASTEXITCODE -ne 0) { throw "git archive failed for baseline (exit code $LASTEXITCODE)" }
    & tar.exe -xf $archivePath -C $baselineContext
    if ($LASTEXITCODE -ne 0) { throw "tar extraction failed for baseline (exit code $LASTEXITCODE)" }

    Invoke-Docker build --file (Join-Path $baselineContext 'production\backend\Dockerfile') --tag $baselineBackend --label $ownerLabel --build-arg "GIT_SHA=$baselineSha" $baselineContext
    Invoke-Docker build --file (Join-Path $baselineContext 'production\frontend\Dockerfile') --tag $baselineFrontend --label $ownerLabel $baselineContext

    Write-Host '[rehearsal] Building candidate from current working tree'
    Invoke-Docker build --file (Join-Path $repoRoot 'production\backend\Dockerfile') --tag $candidateBackend --label $ownerLabel --build-arg "GIT_SHA=$candidateSha" $repoRoot
    Invoke-Docker build --file (Join-Path $repoRoot 'production\frontend\Dockerfile') --tag $candidateFrontend --label $ownerLabel $repoRoot
    Invoke-Docker build --file (Join-Path $repoRoot 'production\backend\qr-key-init.Dockerfile') --tag $qrKeyInitImage --label $ownerLabel $repoRoot

    Write-Host '[rehearsal] Starting isolated PostgreSQL'
    Invoke-Docker network create --label $ownerLabel $network
    Invoke-Docker volume create --label $ownerLabel $volume | Out-Null
    Invoke-Docker volume create --label $ownerLabel $qrVolume | Out-Null
    Invoke-Docker run --name $qrKeyInitContainer --label $ownerLabel --volume "${qrVolume}:/keys" $qrKeyInitImage | Out-Null
    Invoke-Docker run --detach --name $pg --label $ownerLabel --network $network --network-alias postgres `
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
    if (-not $postgresReady) { throw 'PostgreSQL did not become ready after 30 checks (exit code remained nonzero)' }

    Write-Host '[rehearsal] Phase 1: baseline deploy'
    Start-Application -BackendImage $baselineBackend -FrontendImage $baselineFrontend
    Invoke-Smoke 'baseline' $baselineSha
    Stop-Application

    Write-Host '[rehearsal] Phase 2: candidate deploy'
    Start-Application -BackendImage $candidateBackend -FrontendImage $candidateFrontend
    Invoke-Smoke 'candidate' $candidateSha
    Assert-CandidateMigration
    Stop-Application

    Write-Host '[rehearsal] Phase 3: rollback to baseline'
    Start-Application -BackendImage $baselineBackend -FrontendImage $baselineFrontend
    Invoke-Smoke 'rollback' $baselineSha
    Assert-CandidateMigration
    Stop-Application

    Write-Host '[rehearsal] Phase 4: roll-forward to candidate'
    Start-Application -BackendImage $candidateBackend -FrontendImage $candidateFrontend
    Invoke-Smoke 'roll-forward' $candidateSha
    Assert-CandidateMigration
    Stop-Application
}
finally {
    if ($KeepEnvironment) {
        Write-Host "[rehearsal] Keeping environment for debugging (network=$network, volume=$volume, qrVolume=$qrVolume)"
    }
    else {
        $cleanupErrors = @()
        if ($dockerReady) {
            foreach ($resource in @(
                @{ List = @('container', 'ls', '--all', '--quiet'); Remove = @('container', 'rm', '--force') },
                @{ List = @('network', 'ls', '--quiet'); Remove = @('network', 'rm') },
                @{ List = @('volume', 'ls', '--quiet'); Remove = @('volume', 'rm') },
                @{ List = @('image', 'ls', '--quiet'); Remove = @('image', 'rm') }
            )) {
                try {
                    Remove-OwnedDockerResources -ListArguments $resource.List -RemoveArguments $resource.Remove
                } catch {
                    $cleanupErrors += $_.Exception.Message
                }
            }
        }

        if (Test-Path -LiteralPath $buildRoot) {
            try {
                Remove-Item -LiteralPath $buildRoot -Recurse -Force
            } catch {
                $cleanupErrors += "Failed to remove rehearsal build context '$buildRoot': $($_.Exception.Message)"
            }
        }

        if ($cleanupErrors.Count -gt 0) {
            throw "Rehearsal cleanup failed: $($cleanupErrors -join '; ')"
        }
    }
}

Write-Host '[rehearsal] PASS: baseline -> candidate -> baseline -> candidate with one isolated database volume'
