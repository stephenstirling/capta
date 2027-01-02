<#
  Writes the release notes to <ReleaseDir>\notes.md: this version's part of CHANGELOG.md, then how to install and check it.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $ReleaseDir
)
$ErrorActionPreference = 'Stop'
$log = [IO.File]::ReadAllText((Join-Path (Split-Path -Parent $PSScriptRoot) 'CHANGELOG.md')) -replace "`r`n", "`n"
if ($log -notmatch "(?ms)^## $([regex]::Escape($Version))\n+(.+?)\s*(?=^## |\z)") { throw "CHANGELOG.md has nothing for $Version." }
$changes = $Matches[1]
$thumbprint = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList (Join-Path $ReleaseDir 'Capta-signing.cer')).Thumbprint
$repo = 'https://github.com/stephenstirling/capta'
$notes = @"
$changes

## Install

**With Integra:** choose Update, or Install.

**Without it:** download ``Capta-$Version-win-x64.zip``, unzip it into a folder where it can stay, and start ``Capta.exe``.
Windows may say it protected your PC: choose **More info**, then **Run anyway**. Capta is signed with its own certificate,
not a paid one. You don't need to install that certificate, and no administrator is needed.

**Coming from 1.1?** Capta moves your settings, shortcuts, recent captures and startup choice by itself, and keeps a backup.
You can [go back to 1.1.5]($repo/blob/v$Version/docs/going-back.md).

## Check the download

- ``Get-FileHash .\Capta-$Version-win-x64.zip`` matches the line in ``SHA256SUMS.txt``.
- ``Capta.exe`` > Properties > Digital Signatures shows the certificate ``$thumbprint``.
"@
[IO.File]::WriteAllText((Join-Path $ReleaseDir 'notes.md'), ($notes -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
