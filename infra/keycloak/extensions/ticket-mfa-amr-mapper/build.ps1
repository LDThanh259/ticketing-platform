# Builds `infra/keycloak/providers/ticket-mfa.jar` (Keycloak 26 protocol mapper).
#
# The mapper emits the OIDC `amr` claim from Keycloak's user-session note
# `authenticators-completed`. Keycloak 26's built-in AmrProtocolMapper expects an
# older note format and returns [] for conditional-OTP logins; this mapper walks
# the realm authentication flow tree to translate executed execution-ids back to
# providers and maps MFA steps (OTP/WebAuthn) to amr values.
#
# Requires: PowerShell, JDK 17+ (javac/jar), Docker.
# Output:   infra/keycloak/providers/ticket-mfa.jar (mounted to /opt/keycloak/providers)

$ErrorActionPreference = 'Stop'

$extDir = Split-Path -Parent $PSScriptRoot                 # infra/keycloak/extensions
$keycloakDir = Split-Path -Parent $extDir                  # infra/keycloak
$src = Join-Path $PSScriptRoot 'src'
$buildDir = Join-Path $env:TEMP 'ticket-mfa-amr-mapper-build'
$libsDir = Join-Path $buildDir 'kc-libs'
$outDir = Join-Path $buildDir 'out'
$providerJarDir = Join-Path $keycloakDir 'providers'
$image = 'quay.io/keycloak/keycloak:26.0'

New-Item -ItemType Directory -Force -Path $buildDir, $libsDir, $outDir, $providerJarDir | Out-Null

Write-Host "Copying Keycloak runtime jars from image $image ..."
$cid = docker create $image
try {
    docker cp "${cid}:/opt/keycloak/lib/lib/main/." "$libsDir" | Out-Null
} finally {
    docker rm $cid | Out-Null
}

$jars = (Get-ChildItem $libsDir -Filter '*.jar' | ForEach-Object { $_.FullName.Replace('\', '/') }) -join ';'
$sources = (Get-ChildItem $src -Recurse -Filter '*.java' | ForEach-Object { $_.FullName.Replace('\', '/') }) -join "`n"
$opts = "-encoding UTF-8`n-proc:none`n-classpath $jars`n-d `"$($outDir.Replace('\', '/'))`"`n" + $sources
$optsFile = Join-Path $buildDir 'javac-opts.txt'
[System.IO.File]::WriteAllText($optsFile, $opts, [System.Text.UTF8Encoding]::new($false))

Write-Host 'Compiling with javac ...'
Push-Location $buildDir
try {
    & javac "@$optsFile"
    if ($LASTEXITCODE -ne 0) { throw "javac failed (exit $LASTEXITCODE)" }

    $jarOut = Join-Path $providerJarDir 'ticket-mfa.jar'
    & jar cf $jarOut -C out .
    & jar uf $jarOut -C $src META-INF/services/org.keycloak.protocol.ProtocolMapper
    Write-Host "Built: $jarOut"
} finally {
    Pop-Location
}
