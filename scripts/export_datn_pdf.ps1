$ErrorActionPreference = "Stop"
$docx = "F:\Learn\ticketing-platform\docs\DATN-BaoCaoMau.docx"
$pdf  = "F:\Learn\ticketing-platform\docs\DATN-BaoCaoMau.pdf"

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$doc = $word.Documents.Open($docx, $false, $true)

$doc.Fields.Update() | Out-Null
foreach ($toc in $doc.TablesOfContents) { $toc.Update() }
foreach ($tof in $doc.TablesOfFigures) { $tof.Update() }
$doc.Repaginate()

$pages = $doc.ComputeStatistics(2)
$words = $doc.ComputeStatistics(0)
Write-Output "pages=$pages words=$words"

$doc.ExportAsFixedFormat($pdf, 17)
Write-Output "exported"
$doc.Close(0)