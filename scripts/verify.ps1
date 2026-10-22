# Local verification script for developers (Windows PowerShell)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$backendProject = Join-Path $repoRoot 'production\backend\src\Ticketing.Api\Ticketing.Api.csproj'
$frontendRoot = Join-Path $repoRoot 'production\frontend'
$testScript = Join-Path $repoRoot 'scripts\test.ps1'

function Invoke-CheckedNative {
    param(
        [Parameter(Mandatory)][string] $Command,
        [Parameter(Mandatory)][string[]] $Arguments
    )

    Write-Host "[run] $Command $($Arguments -join ' ')"
    & $Command @Arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "$Command exited with code $exitCode."
    }
    Write-Host "[pass] $Command (exit 0)"
}

if (-not (Test-Path $backendProject)) { throw "API project not found: $backendProject" }
if (-not (Test-Path $testScript)) { throw "Backend test script not found: $testScript" }
if (-not (Test-Path (Join-Path $frontendRoot 'package.json'))) { throw "Frontend package.json not found under $frontendRoot" }

Write-Host '== Verify: Backend (.NET) =='
Push-Location $repoRoot
try {
    Invoke-CheckedNative -Command 'dotnet' -Arguments @('restore', $backendProject)
    Invoke-CheckedNative -Command 'dotnet' -Arguments @('build', $backendProject, '-c', 'Release', '--no-restore')

    $powerShellExe = (Get-Process -Id $PID).Path
    Invoke-CheckedNative -Command $powerShellExe -Arguments @('-NoProfile', '-File', $testScript, '-Project', 'Ticketing.Api.Tests')
} finally {
    Pop-Location
}

Write-Host '== Verify: Frontend (Node) =='
Push-Location $frontendRoot
try {
    Invoke-CheckedNative -Command 'npm' -Arguments @('ci')
    Invoke-CheckedNative -Command 'npm' -Arguments @('run', 'build')
} finally {
    Pop-Location
}

Write-Host '== Verify: PASS =='
