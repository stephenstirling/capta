<#
.SYNOPSIS
    Builds Capta 1.2.0's plain program: one folder with Capta.exe and everything it needs, no package, no certificate.
.DESCRIPTION
    Not signed and not a release yet (docs/plan-1.2.0.md). Starting it on a PC with Capta 1.1.x moves that Capta over and
    removes the old one, so try it in a virtual machine first.
#>
param([string]$OutputDir = (Join-Path $env:USERPROFILE '.stirling-build\capta-program'))

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (Test-Path $OutputDir) {
    if ((Get-ChildItem $OutputDir) -and -not (Test-Path (Join-Path $OutputDir 'Capta.exe'))) { throw "$OutputDir holds something other than Capta." }
    Remove-Item $OutputDir -Recurse -Force
}
msbuild (Join-Path $repo 'src\Capta\Capta.csproj') -restore -m -t:Publish -p:Configuration=Release -p:Platform=x64 `
    -p:RuntimeIdentifier=win-x64 -p:CaptaPackaged=false "-p:PublishDir=$OutputDir\" -v:minimal
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Get-ChildItem $OutputDir -Recurse -Filter *.pdb | Remove-Item
foreach ($file in 'Capta.exe', 'Capta.pri', 'LICENSE.txt', 'Assets\Capta.ico', 'Microsoft.UI.Xaml.dll') {
    if (-not (Test-Path (Join-Path $OutputDir $file))) { throw "$file was not published." }
}
'{0}: version {1}, {2:N0} MB' -f $OutputDir, (Get-Item "$OutputDir\Capta.exe").VersionInfo.ProductVersion,
    ((Get-ChildItem $OutputDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
