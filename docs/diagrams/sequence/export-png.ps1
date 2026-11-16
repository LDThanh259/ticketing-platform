param(
    [string]$DrawioPath = 'F:\Apps\draw.io\draw.io.exe',
    [ValidateRange(100, 3000)]
    [int]$Height = 3000
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $DrawioPath -PathType Leaf)) {
    throw "Không tìm thấy draw.io CLI: $DrawioPath"
}
$sequenceDirectory = Join-Path $PSScriptRoot 'by-usecase'
$exportArguments = @('--export', '--format', 'png', '--height', $Height, '--output', ('"{0}"' -f $sequenceDirectory), ('"{0}"' -f $sequenceDirectory))
$exportProcess = Start-Process -FilePath $DrawioPath -ArgumentList $exportArguments -WindowStyle Hidden -PassThru -Wait
if ($exportProcess.ExitCode -ne 0) {
    throw "draw.io export thất bại: exit code $($exportProcess.ExitCode)"
}
$missing = @(Get-ChildItem -LiteralPath $sequenceDirectory -Filter '*.drawio' | Where-Object {
    $pngPath = [System.IO.Path]::ChangeExtension($_.FullName, '.png')
    -not (Test-Path -LiteralPath $pngPath -PathType Leaf) -or (Get-Item -LiteralPath $pngPath).Length -eq 0
})
if ($missing.Count -gt 0) {
    throw "Thiếu PNG: $($missing.Name -join ', ')"
}
Write-Output "Đã xuất PNG cho toàn bộ sequence trong $sequenceDirectory"
