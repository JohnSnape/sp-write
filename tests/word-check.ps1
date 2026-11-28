# Opens SP-Write DOCX exports in Word (hidden) and reports what Word sees.
param([string[]]$Docx = @("$PSScriptRoot\out\sample.docx", "$PSScriptRoot\out\ch23.docx"))
$w = New-Object -ComObject Word.Application
$w.Visible = $false
$w.DisplayAlerts = 0
try {
    foreach ($f in $Docx) {
        $path = (Resolve-Path $f).Path
        $d = $w.Documents.Open($path, $false, $true)   # read-only
        $styles = @{}
        foreach ($p in $d.Paragraphs) { $n = $p.Style.NameLocal; $styles[$n] = 1 + $styles[$n] }
        "$([IO.Path]::GetFileName($path)): pages=$($d.ComputeStatistics(2)) paragraphs=$($d.Paragraphs.Count) footnotes=$($d.Footnotes.Count) tables=$($d.Tables.Count) XE fields=$(@($d.Fields | Where-Object { $_.Type -eq 4 }).Count)"
        "  styles: " + (($styles.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ', ')
        if ($d.Footnotes.Count -gt 0) { "  footnote 1: " + $d.Footnotes.Item(1).Range.Text }
        foreach ($p in $d.Paragraphs) {
            if ($p.Range.ListFormat.ListString -match '^\d') {   # numbered items only
                "  list " + $p.Range.ListFormat.ListString + " " + $p.Range.Text.Trim()
            }
        }
        $pdf = [IO.Path]::ChangeExtension($path, '.word.pdf')
        $d.ExportAsFixedFormat($pdf, 17)
        $d.Close(0)
    }
}
finally { $w.Quit([ref]0) }
