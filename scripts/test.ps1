# Chạy toàn bộ test suite backend .NET — MỖI SUITE MỘT PROCESS RIÊNG.
#
# Vì sao không gộp: nhiều test assembly trong một process dùng chung một
# AssemblyLoadContext; các phiên bản package và shared framework lệch nhau có
# thể gây lỗi giả. Một process cho mỗi suite tránh xung đột assembly.
# Vì sao không tự chạy test bằng reflection: runner tự viết hay `await` thẳng
# kết quả của method `void` đồng bộ và báo fail giả. `dotnet test` là VSTest,
# xử lý cả sync lẫn async — cứ để nó lo.
#
#   .\scripts\test.ps1
#   .\scripts\test.ps1 -Project Ticketing.Catalog.Tests
#   .\scripts\test.ps1 -Filter "FullyQualifiedName~AvailabilityHub"

param(
    [string[]] $Project,
    [string]   $Filter,
    [string]   $Logger,
    [string]   $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$projects = Get-ChildItem (Join-Path $PSScriptRoot '..\production\tests') -Recurse -Filter *.csproj -File |
    Sort-Object FullName
if ($Project) { $projects = $projects | Where-Object { $Project -contains $_.BaseName } }
if (-not $projects) { throw "Không tìm thấy test project nào khớp: $Project" }

# -v n (không phải q): verbosity `q` chặn luôn phần "Error Message"/stack của test đỏ,
# nên CI chỉ thấy dòng [FAIL] mà không biết vì sao. `n` vẫn gọn nhưng in đủ chi tiết.
$extra = @('--nologo', '-v', 'n')
if ($Filter) { $extra += @('--filter', $Filter) }
if ($Logger) { $extra += @('--logger', $Logger) }

$failed = @()
foreach ($p in $projects) {
    Write-Host "== $($p.BaseName) ==" -ForegroundColor Cyan
    & dotnet test $p.FullName -c $Configuration -m:1 -nodeReuse:false @extra
    if ($LASTEXITCODE -ne 0) { $failed += $p.BaseName }
}

if ($failed) {
    Write-Host "FAIL: $($failed -join ', ')" -ForegroundColor Red
    exit 1
}
Write-Host "PASS: $($projects.Count) suite" -ForegroundColor Green
