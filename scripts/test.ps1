# Chạy toàn bộ test suite backend .NET — MỖI SUITE MỘT PROCESS RIÊNG.
#
# Vì sao không gộp: nhiều test assembly trong một process dùng chung một
# AssemblyLoadContext, các package cùng family với shared framework lệch
# version (SignalR.Common 9.0.2 của package vs 9.0.0 của Microsoft.AspNetCore.App
# 9.0) sẽ fail giả. Một process cho mỗi suite thì xanh hoàn toàn.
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
    [string]   $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$projects = Get-ChildItem (Join-Path $PSScriptRoot '..\production\tests') -Recurse -Filter *.csproj -File |
    Sort-Object FullName
if ($Project) { $projects = $projects | Where-Object { $Project -contains $_.BaseName } }
if (-not $projects) { throw "Không tìm thấy test project nào khớp: $Project" }

$extra = @('--nologo', '-v', 'q')
if ($Filter) { $extra += @('--filter', $Filter) }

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
