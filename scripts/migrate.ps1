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
$projectPath = Join-Path $repoRoot 'production\backend\src\Ticketing.Api\Ticketing.Api.csproj'

Write-Host "Migration helper — action=$Action"

switch ($Action) {
    'plan' {
        Get-ChildItem -Path (Join-Path $repoRoot 'production\backend\src\Modules') -Recurse -Filter '*.cs' |
            Where-Object { $_.BaseName -match '^\d{14}_.+' -and $_.BaseName -notmatch '\.Designer$' } |
            Sort-Object Name | ForEach-Object {
                Write-Host " - $($_.BaseName)"
        }
        Write-Host 'These are available EF migrations; pending migrations are reported by the database migration log.'
    }
    'apply' {
        $cs = $env:ConnectionStrings__Postgres
        if ([string]::IsNullOrWhiteSpace($cs)) {
            $cs = $env:PG_CONNECTION_STRING
        }
        if ([string]::IsNullOrWhiteSpace($cs)) {
            throw "Set ConnectionStrings__Postgres (or PG_CONNECTION_STRING) before applying migrations."
        }

        if (-not (Test-Path -LiteralPath $projectPath)) {
            throw "API project was not found at $projectPath."
        }

        Push-Location (Split-Path -Parent $projectPath)
        try {
            $env:ConnectionStrings__Postgres = $cs
            $env:Migrations__ApplyOnStartup = 'false'
            dotnet build $projectPath --configuration Release
            if ($LASTEXITCODE -ne 0) { throw "Backend build failed." }
            dotnet run --no-build --configuration Release --project $projectPath -- --migrate
            if ($LASTEXITCODE -ne 0) { throw "Migration apply failed." }
            Write-Host "Migrations applied successfully."
        } finally {
            Pop-Location
        }
    }
}
