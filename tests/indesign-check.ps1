# Checks SP-Write's ICML and IDML exports in a real InDesign through COM.
# Opens no windows for the documents it creates and closes them unsaved.
# -Join "a.icml;b.icml" also places several stories into one document and runs
# tools\link-anchors.jsx on it, reporting the hyperlinks before and after.
param(
    [string]$Icml = "$PSScriptRoot\out\sample.icml",
    [string]$Idml = "$PSScriptRoot\out\sample.idml",
    [string]$Pdf = "",
    [string]$Join = ""
)
$id = New-Object -ComObject InDesign.Application.2025
$js = Get-Content -Raw "$PSScriptRoot\indesign-check.jsx"
$joined = ($Join -split ';' | Where-Object { $_ } | ForEach-Object { (Resolve-Path $_).Path }) -join ';'
$args2 = [object[]]@((Resolve-Path $Icml).Path, (Resolve-Path $Idml).Path, $Pdf, $joined,
    (Resolve-Path "$PSScriptRoot\..\tools\link-anchors.jsx").Path)
# 1246973031 = ScriptLanguage.JAVASCRIPT
$id.DoScript($js, 1246973031, $args2)
