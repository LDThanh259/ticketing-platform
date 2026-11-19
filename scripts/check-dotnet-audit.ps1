# Chặn advisory NuGet Critical/High XUẤT HIỆN MỚI trên solution.
#
# Vì sao cần script thay vì gọi thẳng `dotnet list package --vulnerable`: lệnh đó
# luôn exit 0, nên tự nó không phải là một gate. Ở đây ta đọc output và fail nếu có
# package Critical/High nằm NGOÀI danh sách baseline.
#
# Baseline duy nhất — R-04 trong
# docs/reviews/2026-11-19-mvp-business-technical-traceability.md:
#   SixLabors.ImageSharp 3.1.8 — bản vá yêu cầu license thương mại cho build Release,
#   môi trường kiểm chứng chưa có license. Mọi advisory High/Critical khác đều fail,
#   nên baseline không thể phình ra trong im lặng.
#
#   pwsh ./scripts/check-dotnet-audit.ps1
#   pwsh ./scripts/check-dotnet-audit.ps1 -Solution production/backend/Ticketing.sln

param(
    [string]   $Solution = 'production/Ticketing.sln',
    [string[]] $BaselinePackages = @('SixLabors.ImageSharp')
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $root $Solution
if (-not (Test-Path $solutionPath)) {
    throw "Không tìm thấy solution: $solutionPath"
}

Write-Host "== dotnet list package --vulnerable --include-transitive ==" -ForegroundColor Cyan
# 2>&1 trên native command trả về ErrorRecord trong cả Windows PowerShell 5.1 lẫn
# pwsh 7, nên cast sang string trước khi parse.
$output = @(& dotnet list $solutionPath package --vulnerable --include-transitive 2>&1 |
    ForEach-Object { $_.ToString() })
$output | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) {
    throw "dotnet list thất bại (exit $LASTEXITCODE)."
}

# Nếu không thấy bảng advisory, tức là output không đọc được (ví dụ NuGet không tải
# nổi vulnerability database). Fail closed thay vì xanh âm thầm.
if (-not ($output -match 'vulnerable packages')) {
    throw "Không đọc được output của dotnet list: không thấy bảng 'vulnerable packages'."
}

# Mỗi project in ra một bảng dạng:
#   Transitive Package        Resolved   Severity   Advisory URL
#   > SixLabors.ImageSharp    3.1.8      Moderate   https://github.com/advisories/GHSA-rxmq-m78w-7wmc
#                              High       https://github.com/advisories/GHSA-v76p-62qx-wwq2
# Dòng đầu mở đầu bằng `>` và mang tên package; các dòng sau chỉ có severity + URL,
# nên phải giữ tên package của dòng trước — nếu không sẽ bỏ sót đúng các advisory
# High/Critical thứ 2 trở đi (ở ImageSharp, advisory đầu tiên là Moderate).
$findings = [System.Collections.Generic.List[object]]::new()
$currentPackage = $null

foreach ($line in $output) {
    $trimmed = $line.Trim()

    if ($trimmed -match '^Project `.*` has the following') {
        $currentPackage = $null
        continue
    }

    if ($trimmed.StartsWith('>')) {
        $tokens = ($trimmed -replace '^>\s*', '') -split '\s+'
        if ($tokens.Count -lt 3) { continue }

        $currentPackage = $tokens[0]
        $severity = $tokens[-2]
        $advisory = $tokens[-1]
        if ($severity -in @('Critical', 'High', 'Moderate', 'Low') -and $advisory -match '^https?://') {
            $findings.Add([pscustomobject]@{ Package = $currentPackage; Severity = $severity; Advisory = $advisory })
        }

        continue
    }

    # Dòng tiếp của cùng package: "<severity> <advisory-url>".
    if ($null -eq $currentPackage) { continue }

    $tokens = $trimmed -split '\s+'
    if ($tokens.Count -ne 2) { continue }

    $severity = $tokens[0]
    $advisory = $tokens[1]
    if ($severity -in @('Critical', 'High', 'Moderate', 'Low') -and $advisory -match '^https?://') {
        $findings.Add([pscustomobject]@{ Package = $currentPackage; Severity = $severity; Advisory = $advisory })
    }
}

$baseline = @($findings | Where-Object {
    $_.Severity -in @('Critical', 'High') -and $BaselinePackages -contains $_.Package
})
$blocking = @($findings | Where-Object {
    $_.Severity -in @('Critical', 'High') -and $BaselinePackages -notcontains $_.Package
})

foreach ($entry in $baseline) {
    $message = "$($entry.Package) còn advisory $($entry.Severity) trong baseline R-04: $($entry.Advisory)"
    if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host "::warning::$message" }
    else { Write-Warning $message }
}

if ($blocking.Count -gt 0) {
    $details = ($blocking | ForEach-Object { "  - $($_.Package) $($_.Severity) $($_.Advisory)" }) -join "`n"
    throw "Phát hiện advisory Critical/High NGOÀI baseline (R-04):`n$details"
}

Write-Host "PASS: không có advisory Critical/High ngoài baseline." -ForegroundColor Green