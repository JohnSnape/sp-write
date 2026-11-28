# Draws the SP-Write icon (a page with dot-command lines) and writes a multi-size
# .ico with PNG images inside: 16, 24, 32, 48, 64, 128, 256.
param([string]$Out = "$PSScriptRoot\..\src\SP-Write.ico")
Add-Type -AssemblyName System.Drawing

function Draw([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $f = $s / 256.0
    # page with a folded corner
    $page = New-Object System.Drawing.Drawing2D.GraphicsPath
    $l = 40 * $f; $t = 16 * $f; $r = 216 * $f; $b = 240 * $f; $fold = 52 * $f
    $page.AddLines([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF $l, $t),
        (New-Object System.Drawing.PointF ($r - $fold), $t),
        (New-Object System.Drawing.PointF $r, ($t + $fold)),
        (New-Object System.Drawing.PointF $r, $b),
        (New-Object System.Drawing.PointF $l, $b)))
    $page.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255))), $page)
    $pw = [Math]::Max(1.0, 8 * $f)
    $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(31, 78, 121)), $pw), $page)
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200, 214, 230))),
        [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ($r - $fold), $t),
            (New-Object System.Drawing.PointF ($r - $fold), ($t + $fold)),
            (New-Object System.Drawing.PointF $r, ($t + $fold))))
    # lines: each starts with a blue dot command, then gray text
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0, 85, 176))
    $gray = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(120, 120, 120))
    $rows = if ($s -le 24) { @(96, 156, 212) } else { @(86, 128, 170, 212) }
    $lineH = if ($s -le 24) { 30 * $f } else { 20 * $f }
    $i = 0
    foreach ($y in $rows) {
        $yy = $y * $f
        $g.FillEllipse($blue, 62 * $f, $yy - $lineH / 2, $lineH, $lineH)
        $len = if ($i % 2 -eq 0) { 112 } else { 80 }
        $g.FillRectangle($gray, 62 * $f + $lineH * 1.6, $yy - $lineH / 2 + $lineH * 0.15, $len * $f, $lineH * 0.7)
        $i++
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) {
    $ms = New-Object System.IO.MemoryStream
    (Draw $s).Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
}
$fs = [System.IO.File]::Create((Join-Path (Resolve-Path (Split-Path $Out)) (Split-Path $Out -Leaf)))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($k = 0; $k -lt $sizes.Count; $k++) {
    $s = $sizes[$k]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$k].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$k].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
(Draw 256).Save("$PSScriptRoot\..\docs\icon-256.png", [System.Drawing.Imaging.ImageFormat]::Png)
"wrote $Out"
