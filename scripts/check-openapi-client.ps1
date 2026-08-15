# Generates the typed OpenAPI client and fails if committed output drifts.
$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
Push-Location (Join-Path $repoRoot 'production\frontend')
try {
    if (-not (Test-Path 'node_modules\openapi-typescript')) {
        npm install
    }
    npm run generate:api
    git diff --exit-code -- src/shared/api.generated.ts
    if ($LASTEXITCODE -ne 0) {
        throw "OpenAPI client drift detected. Run npm run generate:api and commit src/shared/api.generated.ts."
    }
    Write-Host "OpenAPI client is up to date."
} finally {
    Pop-Location
}
