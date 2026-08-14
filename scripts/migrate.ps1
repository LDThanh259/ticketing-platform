<#
Local migration helper (placeholder)
This script is intentionally lightweight: the project should adopt a migration tool (dotnet-ef, Flyway, or Liquibase) in CI.
#>

param(
    [string]$Action = 'plan' # plan | apply
)

Write-Host "Migration helper — action=$Action"

switch ($Action.ToLower()) {
    'plan' {
        Write-Host "Available migrations:"
        Get-ChildItem -Path "$(Resolve-Path ..)\production\backend\Migrations" -Filter "V*.sql" | ForEach-Object { Write-Host " - "$_.Name }
    }
    'apply' {
        Write-Host "Apply migrations is environment-specific. Example using psql:"
        Write-Host "psql \"$env:PG_CONNECTION_STRING\" -f production/backend/Migrations/V000__init.sql"
        Write-Host "Or install dotnet-ef and run: dotnet ef database update"
    }
    default {
        Write-Host "Unknown action. Use 'plan' or 'apply'"
    }
}
