<#
.SYNOPSIS
    Builds the committed code as "Capta Preview", a package that installs next to the real Capta.

.DESCRIPTION
    For trying a change on your own PC before it is released. The preview has its own name, settings and Recent
    captures, and never starts with Windows, so the installed Capta is left as it is. It is signed like
    Build-SelfSigned.ps1's package, so a PC that already trusts that certificate needs no administrator.

    It builds a copy of the last commit (not uncommitted changes), so the repository isn't touched. Nothing is
    installed: double-click the file it names. To remove it, uninstall "Capta Preview" from the Start menu.

.PARAMETER OutputDir
    Where the copy is built and the package goes. Keep it on a local disk.
#>
[CmdletBinding()]
param([string]$OutputDir = (Join-Path $env:USERPROFILE '.stirling-build\capta-preview'))

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$source = Join-Path $OutputDir 'source'
$signed = Join-Path $OutputDir 'signed'
New-Item -ItemType Directory -Force $OutputDir | Out-Null
foreach ($old in $source, $signed) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force $source | Out-Null

$archive = Join-Path $OutputDir 'source.zip'
git -C $repo archive --format=zip -o $archive HEAD
if ($LASTEXITCODE -ne 0) { throw 'git archive failed.' }
Expand-Archive $archive $source -Force
Remove-Item $archive

# The commit count as the fourth number: Windows won't replace a package by a different one of the same version, so
# this lets a newer preview install over an older one. Capta itself shows only the first three numbers.
$build = [int](git -C $repo rev-list --count HEAD)
# Its own identity and name, so Windows treats it as another app, and no start at sign-in.
$manifest = Join-Path $source 'src\Capta\Package.appxmanifest'
$text = [IO.File]::ReadAllText($manifest)
foreach ($change in @(
        @('Name="StephenStirling.Capta"', 'Name="StephenStirling.Capta.Preview"'),
        @('<DisplayName>Capta</DisplayName>', '<DisplayName>Capta Preview</DisplayName>'),
        @('DisplayName="Capta"', 'DisplayName="Capta Preview"'),
        @('TaskId="CaptaStartup" Enabled="true"', 'TaskId="CaptaStartup" Enabled="false"'))) {
    if (-not $text.Contains($change[0])) { throw "Package.appxmanifest has no $($change[0])." }
    $text = $text.Replace($change[0], $change[1])
}
# The app asks Windows to start it at sign-in on its first run; the preview must not.
$startup = Join-Path $source 'src\Capta\Services\StartupTaskService.cs'
$code = [IO.File]::ReadAllText($startup)
$ask = 'if (task.State == StartupTaskState.Disabled)'
if (-not $code.Contains($ask)) { throw 'StartupTaskService.cs no longer asks for start at sign-in the same way.' }
[IO.File]::WriteAllText($startup, $code.Replace($ask, 'if (false)'))
$text = [regex]::Replace($text, '(?s)(<Identity\b.*?\bVersion="\d+\.\d+\.\d+)\.\d+"', "`${1}.$build`"", 1)
if ($text -notmatch "\.$build`"") { throw 'Could not set the preview''s version.' }
[IO.File]::WriteAllText($manifest, $text)

& (Join-Path $source 'tools\selfsign\Build-SelfSigned.ps1') -SkipInstall -OutputDir $signed

[xml]$xml = $text
$version = [version]$xml.Package.Identity.Version
$bundle = Get-ChildItem $signed -Filter *.msixbundle | Select-Object -First 1
$preview = Join-Path $OutputDir "Capta-Preview-$version.msixbundle"
Move-Item $bundle.FullName $preview -Force
$thumbprint = (Get-AuthenticodeSignature $preview).SignerCertificate.Thumbprint

Write-Host ''
Write-Host "Preview: $preview"
if (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $thumbprint) {
    Write-Host 'Double-click it to install. Uninstall "Capta Preview" from the Start menu when you are done.'
}
else {
    Write-Host 'This PC does not trust the certificate yet. Once, in an ADMINISTRATOR PowerShell:'
    Write-Host "    Import-Certificate -FilePath '$(Join-Path $signed 'Capta-selfsigned.cer')' -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
    Write-Host 'Then double-click the preview to install it.'
}
