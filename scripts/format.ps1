# Run project formatting helpers
# Requires dotnet-format to be installed (dotnet tool install -g dotnet-format)

$ErrorActionPreference = 'Stop'

Write-Host "Running formatter checks..."

# Backend (if dotnet-format available)
try {
    dotnet tool run dotnet-format -v diagnostic -w
} catch {
    Write-Host "dotnet-format not available. Install with: dotnet tool install -g dotnet-format or add to tool manifest. Skipping backend format."
}

# Frontend
Push-Location "$(Resolve-Path ..)\production\frontend"
try {
    if (Test-Path package.json) {
        npm ci --silent
        npm run format
    }
} finally { Pop-Location }

Write-Host "Format step complete."
