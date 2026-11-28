# Builds the release folder and zip:
#   dist\SP-Write\            SP-Write.exe, Scintilla DLLs, the command reference PDF
#   dist\SP-Write-<ver>-win-x64.zip
# The reference PDF is regenerated from the built-in commands through SP-Write's own
# DOCX export and Word (Word must be installed to rebuild it).
param([switch]$SkipPdf)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
$src = "$root\src"
$out = "$root\dist\SP-Write"
[xml]$proj = Get-Content "$src\SPWrite.csproj"
$ver = $proj.Project.PropertyGroup.Version

$running = Get-Process SP-Write -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$out\*" }
if ($running) { throw "SP-Write is running from $out; close it first (it may hold unsaved work)." }
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
dotnet publish "$src\SPWrite.csproj" -c Release -r win-x64 --self-contained false -o $out -p:DebugType=none
if ($LASTEXITCODE) { throw "publish failed" }
# Scintilla.NET loads its native DLLs from runtimes\win-x64\native. This is an x64
# build, so the arm64 and x86 copies are never used, nor are the copies at the root.
Remove-Item -Recurse -Force "$out\runtimes\win-arm64", "$out\runtimes\win-x86" -ErrorAction SilentlyContinue
Remove-Item "$out\Scintilla.dll", "$out\Lexilla.dll" -ErrorAction SilentlyContinue
Remove-Item "$out\SP-Write.commands.txt" -ErrorAction SilentlyContinue      # a stray copy would make it 'portable'

$docs = "$root\docs"
if (-not $SkipPdf) {
    # build the reference from the shipped defaults, not this PC's own settings
    $tmpSettings = "$out\SP-Write.commands.txt"
    & "$out\SP-Write.exe" --defaults $tmpSettings | Out-Null
    & "$out\SP-Write.exe" --reference "$docs\SP-Write Commands.spw" | Out-Null
    & "$out\SP-Write.exe" --export "$docs\SP-Write Commands.spw" "$docs\SP-Write Commands.docx" | Out-Null
    Remove-Item $tmpSettings
    $w = New-Object -ComObject Word.Application
    try {
        $w.Visible = $false
        $d = $w.Documents.Open("$docs\SP-Write Commands.docx", $false, $true)
        $d.ExportAsFixedFormat("$docs\SP-Write Commands.pdf", 17)
        $d.Close(0)
    } finally { $w.Quit([ref]0) }
}
Copy-Item "$docs\SP-Write Commands.pdf" $out
Copy-Item "$root\LICENSE" "$out\LICENSE.txt"
Copy-Item "$root\THIRD-PARTY-NOTICES.txt" $out
Copy-Item "$root\tools\link-anchors.jsx" $out   # joins links between stories placed in one InDesign document

$zip = "$root\dist\SP-Write-$ver-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
"built $zip"
Get-ChildItem $out | Select-Object Name, Length
