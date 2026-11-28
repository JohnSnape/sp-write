# Opens SP-Write DOCX exports in Word (hidden) and reports what Word sees.
# Links: counts hyperlinks and bookmarks, and checks that every link's bookmark exists,
# in the same document or (for Other.docx#bookmark links) in that file beside it.
param([string[]]$Docx = @("$PSScriptRoot\out\sample.docx", "$PSScriptRoot\out\ch23.docx"),
      [switch]$NoPdf)
$w = New-Object -ComObject Word.Application
$w.Visible = $false
$w.DisplayAlerts = 0
$others = @{}   # other docx path -> opened document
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

        $links = @($d.Hyperlinks)
        foreach ($fn in @($d.Footnotes)) { $links += @($fn.Range.Hyperlinks) }
        "  hyperlinks=$($links.Count) bookmarks=$($d.Bookmarks.Count)"
        $ok = 0; $bad = 0; $shown = 0
        foreach ($h in $links) {
            $addr = $h.Address; $sub = $h.SubAddress
            if (-not $addr) { $found = $d.Bookmarks.Exists($sub); $where = "#$sub" }
            elseif ($addr -match '^https?:') { $found = $true; $where = "$addr" + $(if ($sub) { "#$sub" } else { "" }) }
            else {
                $other = Join-Path (Split-Path $path) ([Uri]::UnescapeDataString($addr))
                if (-not $others.ContainsKey($other)) {
                    $others[$other] = if (Test-Path $other) { $w.Documents.Open($other, $false, $true) } else { $null }
                }
                $found = $others[$other] -ne $null -and $others[$other].Bookmarks.Exists($sub)
                $where = "$addr#$sub"
            }
            if ($found) { $ok++ } else { $bad++ }
            if ($shown -lt 8 -or -not $found) {
                "  link '" + $h.TextToDisplay + "' -> $where" + $(if ($found) { "" } else { "  [MISSING]" })
                $shown++
            }
        }
        if ($links.Count) { "  link targets found: $ok, missing: $bad" }

        if (-not $NoPdf) {
            $pdf = [IO.Path]::ChangeExtension($path, '.word.pdf')
            $d.ExportAsFixedFormat($pdf, 17)
        }
        $d.Close(0)
    }
}
finally {
    foreach ($o in $others.Values) { if ($o) { try { $o.Close(0) } catch { } } }   # may already be closed
    $w.Quit([ref]0)
}
