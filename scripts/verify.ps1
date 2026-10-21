# Local verification script for developers (Windows PowerShell)
# Runs a basic set of checks: backend build/test and frontend install/build

$ErrorActionPreference = 'Stop'

Write-Host "== Verify: Backend (.NET 10) =="
Push-Location "$(Resolve-Path ..)\production\backend"
try {
    dotnet restore Ticketing.Api.csproj
    dotnet build Ticketing.Api.csproj -c Release --no-restore
    if (Test-Path "..\..\tests\Ticketing.Api.Tests.csproj") {
        dotnet test "..\..\tests\Ticketing.Api.Tests.csproj" -c Release --no-build --verbosity normal
    } else {
        Write-Host "No tests project found at tests/Ticketing.Api.Tests.csproj — skipping tests"
    }
} finally {
    Pop-Location
}

Write-Host "== Verify: Frontend (Node) =="
Push-Location "$(Resolve-Path ..)\production\frontend"
try {
    if (Test-Path package.json) {
        npm ci
        npm run build
    } else {
        Write-Host "No package.json found in production/frontend — skipping frontend checks"
    }
} finally {
    Pop-Location
}

Write-Host "== Verify: Basic checks complete =="
