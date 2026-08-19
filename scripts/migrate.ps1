<#
Applies production foundation SQL migrations against ConnectionStrings:Postgres.

Usage:
  $env:ConnectionStrings__Postgres = "Host=localhost;Port=5432;Database=ticketing;Username=...;Password=..."
  .\scripts\migrate.ps1
  .\scripts\migrate.ps1 -Action plan
#>

param(
    [ValidateSet('plan', 'apply')]
    [string]$Action = 'apply'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$migrationsDir = Join-Path $repoRoot 'production\backend\Migrations'

Write-Host "Migration helper — action=$Action"

switch ($Action) {
    'plan' {
        Get-ChildItem -Path $migrationsDir -Filter 'V*.sql' | Sort-Object Name | ForEach-Object {
            Write-Host " - $($_.Name)"
        }
    }
    'apply' {
        $cs = $env:ConnectionStrings__Postgres
        if ([string]::IsNullOrWhiteSpace($cs)) {
            $cs = $env:PG_CONNECTION_STRING
        }
        if ([string]::IsNullOrWhiteSpace($cs)) {
            throw "Set ConnectionStrings__Postgres (or PG_CONNECTION_STRING) before applying migrations."
        }

        Push-Location (Join-Path $repoRoot 'production\backend')
        try {
            $env:ConnectionStrings__Postgres = $cs
            $env:Migrations__ApplyOnStartup = 'false'
            dotnet run --no-build --configuration Release -- --migrate 2>$null
            if ($LASTEXITCODE -ne 0) {
                dotnet build Ticketing.Api.csproj -c Release
                if ($LASTEXITCODE -ne 0) { throw "Backend build failed." }
                dotnet run --no-build --configuration Release -- --migrate
            }
            if ($LASTEXITCODE -ne 0) { throw "Migration apply failed." }
            Write-Host "Migrations applied successfully."
        } finally {
            Pop-Location
        }
    }
}
