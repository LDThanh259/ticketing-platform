param(
    [switch]$Check,
    # Chỉ nạp 30 sự kiện mẫu (9 danh mục, 3 BTC) — không đụng seed 3 sự kiện gốc.
    [switch]$BulkOnly,
    # Local/MinIO: phải trùng Media__StorageProvider của API trong Compose, nếu không
    # media_assets sẽ ghi provider khác với provider API đang dùng để đọc object.
    [ValidateSet('MinIO', 'Local')]
    [string]$Storage
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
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

function Get-ComposeValue([string]$name, [string]$fallback) {
    $fromEnv = [Environment]::GetEnvironmentVariable($name)
    if ($fromEnv) { return $fromEnv }
    if ($composeValues.ContainsKey($name) -and $composeValues[$name]) { return $composeValues[$name] }
    return $fallback
}

$database = Get-ComposeValue 'POSTGRES_DB' 'ticketing_dev'
$user = Get-ComposeValue 'POSTGRES_USER' 'postgres'
$password = Get-ComposeValue 'POSTGRES_PASSWORD' 'postgres'
$storageProvider = if ($Storage) { $Storage } else { Get-ComposeValue 'MEDIA_STORAGE_PROVIDER' 'MinIO' }

if ($database -cne 'ticketing_dev') {
    throw "Seed refused: resolved Compose database name is '$database', expected ticketing_dev."
}

# Mặc định MinIO trong docker-compose.yml; chỉ đổi khi .env override.
$minioUser = Get-ComposeValue 'MINIO_ROOT_USER' 'minioadmin'
$minioPassword = Get-ComposeValue 'MINIO_ROOT_PASSWORD' 'minioadmin'
$minioBucket = Get-ComposeValue 'MEDIA_MINIO_BUCKET' 'ticketing-media'

$previous = @{
    TICKETING_SEED_CONN          = $env:TICKETING_SEED_CONN
    TICKETING_SEED_MEDIA_ROOT    = $env:TICKETING_SEED_MEDIA_ROOT
    TICKETING_SEED_STORAGE       = $env:TICKETING_SEED_STORAGE
    TICKETING_SEED_MINIO_ENDPOINT     = $env:TICKETING_SEED_MINIO_ENDPOINT
    TICKETING_SEED_MINIO_ACCESS_KEY   = $env:TICKETING_SEED_MINIO_ACCESS_KEY
    TICKETING_SEED_MINIO_SECRET_KEY   = $env:TICKETING_SEED_MINIO_SECRET_KEY
    TICKETING_SEED_MINIO_BUCKET       = $env:TICKETING_SEED_MINIO_BUCKET
}
try {
    $env:TICKETING_SEED_CONN = "Host=ticketing-postgres;Port=5432;Database=$database;Username=$user;Password=$password"
    $env:TICKETING_SEED_MEDIA_ROOT = '/media'
    $env:TICKETING_SEED_STORAGE = $storageProvider
    $env:TICKETING_SEED_MINIO_ENDPOINT = 'minio:9000'
    $env:TICKETING_SEED_MINIO_ACCESS_KEY = $minioUser
    $env:TICKETING_SEED_MINIO_SECRET_KEY = $minioPassword
    $env:TICKETING_SEED_MINIO_BUCKET = $minioBucket

    $dockerArgs = @(
        'run', '--rm', '--network', 'ticketing-platform_default',
        '--mount', "type=bind,source=$repoRoot,target=/work",
        '--mount', 'type=volume,source=ticketing-platform_media-data,target=/media',
        '--env', 'TICKETING_SEED_CONN', '--env', 'TICKETING_SEED_MEDIA_ROOT',
        '--env', 'TICKETING_SEED_STORAGE',
        '--env', 'TICKETING_SEED_MINIO_ENDPOINT', '--env', 'TICKETING_SEED_MINIO_ACCESS_KEY',
        '--env', 'TICKETING_SEED_MINIO_SECRET_KEY', '--env', 'TICKETING_SEED_MINIO_BUCKET',
        '--workdir', '/work/production/backend/tools/DbSeeder',
        'mcr.microsoft.com/dotnet/sdk:10.0', 'dotnet', 'run', '--',
        '--media-root=/media'
    )
    if ($Check) { $dockerArgs += '--check' }
    if ($BulkOnly) { $dockerArgs += '--bulk-only' }

    & docker @dockerArgs
    if ($LASTEXITCODE -ne 0) {
        throw "DbSeeder exited with code $LASTEXITCODE."
    }
}
finally {
    foreach ($key in $previous.Keys) {
        Set-Item -Path "Env:$key" -Value $previous[$key] -ErrorAction SilentlyContinue
    }
}