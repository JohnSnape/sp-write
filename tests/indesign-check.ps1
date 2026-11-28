# Checks SP-Write's ICML and IDML exports in a real InDesign through COM.
# Opens no windows for the documents it creates and closes them unsaved.
param(
    [string]$Icml = "$PSScriptRoot\out\sample.icml",
    [string]$Idml = "$PSScriptRoot\out\sample.idml",
    [string]$Pdf = ""
)
$id = New-Object -ComObject InDesign.Application.2025
$js = Get-Content -Raw "$PSScriptRoot\indesign-check.jsx"
$args2 = [object[]]@((Resolve-Path $Icml).Path, (Resolve-Path $Idml).Path, $Pdf)
# 1246973031 = ScriptLanguage.JAVASCRIPT
$id.DoScript($js, 1246973031, $args2)
