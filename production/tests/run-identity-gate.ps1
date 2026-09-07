<#
.SYNOPSIS
    IDENTITY-MIG-014 — chạy lại regression gate identity (dual-provider matrix subset
    chạy được trong môi trường không có PostgreSQL thật + hướng dẫn Postgres-gated).

.DESCRIPTION
    - Full suite Ticketing.Api.Tests (không cần Postgres; dùng InMemory identity).
    - Các nhóm matrix theo tài liệu docs/module-identity/04 §12 và task card 014.
    - Khi có DB thật: set $env:TICKETING_TEST_DB=1 (hoặc theo pattern test gated) và
      bật -PostgresGated để chạy thêm các case Postgres (import/reconcile/cleanup).

.NOTES
    Evidence được lưu vào docs/reports/gate-evidence/.
#>
[CmdletBinding()]
param(
    [switch]$PostgresGated
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$testProject = Join-Path $repoRoot 'production\tests\Ticketing.Api.Tests.csproj'
# Evidence ghi ra temp (không commit) — dán kết quả vào report task.
$evidenceDir = Join-Path ([IO.Path]::GetTempPath()) 'ticketing-identity-gate'
New-Item -ItemType Directory -Force -Path $evidenceDir | Out-Null
$evidenceFile = Join-Path $evidenceDir ("identity-gate-{0}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))

function Invoke-GateRun([string]$Label, [string]$Filter = '') {
    Write-Host "=== $Label ===" -ForegroundColor Cyan
    $argsList = @('test', $testProject, '--nologo', '-v', 'q')
    if ($Filter) { $argsList += @('--filter', $Filter) }
    $output = & dotnet @argsList 2>&1 | Out-String
    $output | Tee-Object -FilePath $evidenceFile -Append
    if ($LASTEXITCODE -ne 0) {
        throw "Gate run failed: $Label"
    }
}

try {
    Invoke-GateRun 'Full regression suite'
    Invoke-GateRun 'Matrix: OIDC/issuer/keys (Bearer dual issuer, OpenIddict foundation, key rotation)' `
        'FullyQualifiedName~BearerDualIssuerTests|FullyQualifiedName~AuthServerKeyRotationTests|FullyQualifiedName~OpenIddictServerFoundationTests'
    Invoke-GateRun 'Matrix: CSRF/CORS/rate-limit/problem contract' `
        'FullyQualifiedName~CsrfMiddlewareTests|FullyQualifiedName~RateLimitTests|FullyQualifiedName~ProblemDetailsContractTests'
    Invoke-GateRun 'Matrix: account/MFA/session lifecycle' `
        'FullyQualifiedName~MfaPrivilegedPolicyTests|FullyQualifiedName~AccountRegistrationTests|FullyQualifiedName~SessionLifecycleTests'
    Invoke-GateRun 'Matrix: RBAC/org/audit/admin' `
        'FullyQualifiedName~RbacServiceTests|FullyQualifiedName~OrgAuthorizationTests|FullyQualifiedName~AdminApiTests|FullyQualifiedName~AuditLogTests'
    Invoke-GateRun 'Matrix: import/schema/migration/cutover' `
        'FullyQualifiedName~KeycloakUserImportTests|FullyQualifiedName~AuthDbContextModelTests|FullyQualifiedName~MigrationCutoverTests|FullyQualifiedName~IdentitySchemaTests'

    if ($PostgresGated) {
        Write-Host 'Postgres-gated step: chạy các test yêu cầu DB thật (import/reconcile/cleanup/OpenIddict token store).'
        Write-Host '  - Set env TICKETING_TEST_DB theo pattern OutboxLeaseTests/InventoryTestFixture.'
        Write-Host '  - DB phải có sẵn migration auth + public (xem runbook 06 §3) và SNAPSHOT PII đã che.'
        # Thêm lệnh/filter Postgres-gated tại đây khi các test đó tồn tại.
    }

    Write-Host "Evidence written to: $evidenceFile"
}
catch {
    Write-Error $_
    exit 1
}
