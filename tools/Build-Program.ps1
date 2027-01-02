<#
.SYNOPSIS
    Builds Capta 1.2.0's plain program: one folder with Capta.exe and everything it needs, no package, no certificate.
.DESCRIPTION
    Not signed; Build-Release.ps1 does that. Starting it on a PC with Capta 1.1.x moves that Capta over and removes the
    old one. To only try a change, use -Preview.
.PARAMETER Version
    Instead of the version in Capta.csproj.
.PARAMETER Preview
    "Capta Preview", to try beside the installed Capta: CaptaPreview.exe has its own settings and Recent captures, takes
    no shortcuts, never starts with Windows and moves nothing. Delete its folder and %LocalAppData%\Capta Preview to remove it.
#>
param([string]$OutputDir, [string]$Version, [switch]$Preview)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$name = if ($Preview) { 'CaptaPreview' } else { 'Capta' }
if (-not $OutputDir) { $OutputDir = Join-Path $env:USERPROFILE ".stirling-build\$(if ($Preview) { 'capta-preview-plain' } else { 'capta-program' })" }
if (Test-Path $OutputDir) {
    if ((Get-ChildItem $OutputDir) -and -not (Test-Path (Join-Path $OutputDir "$name.exe"))) { throw "$OutputDir holds something other than Capta." }
    Remove-Item $OutputDir -Recurse -Force
}
msbuild (Join-Path $repo 'src\Capta\Capta.csproj') -restore -m -t:Publish -p:Configuration=Release -p:Platform=x64 `
    -p:RuntimeIdentifier=win-x64 -p:CaptaPackaged=false -p:CaptaPreview=$($Preview.ToString().ToLower()) $(if ($Version) { "-p:Version=$Version" }) "-p:PublishDir=$OutputDir\" -v:minimal
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Get-ChildItem $OutputDir -Recurse -Filter *.pdb | Remove-Item
foreach ($file in "$name.exe", "$name.pri", 'LICENSE.txt', 'Assets\Capta.ico', 'Microsoft.UI.Xaml.dll') {
    if (-not (Test-Path (Join-Path $OutputDir $file))) { throw "$file was not published." }
}
'{0}: version {1}, {2:N0} MB' -f $OutputDir, (Get-Item "$OutputDir\$name.exe").VersionInfo.ProductVersion,
    ((Get-ChildItem $OutputDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
