<#
  Builds the Capta release files: publish, sign (optional), zip, checksums.
  Used by the release workflow and runnable on your own PC for a dry run.

  Output in -OutDir:
    Capta-<Version>-win-x64.zip
    SHA256SUMS.txt
    Capta-signing.cer        (only when a certificate is given)

  Signing: pass -PfxPath and set the CAPTA_PFX_PASSWORD environment variable.
  -TestCertificate signs with a throwaway certificate instead, for a pull request or a test.
  With neither, the build is left unsigned.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $OutDir,
    [string] $PfxPath,
    [switch] $TestCertificate,
    [string] $TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$name = "Capta-$Version-win-x64"

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$stage = Join-Path $OutDir $name
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }

Write-Host "== Publishing $name"
& (Join-Path $PSScriptRoot 'Build-Program.ps1') -OutputDir $stage -Version $Version

$ours = @(Get-ChildItem $stage -File | Where-Object { $_.Name -in 'Capta.exe', 'Capta.dll', 'Stirling.Shared.dll' })
if ($ours.Count -ne 3) { throw "Expected Capta.exe, Capta.dll and Stirling.Shared.dll, found $($ours.Name -join ', ')." }
if (-not (Test-Path (Join-Path $stage 'LICENSE.txt'))) { throw "Capta's LICENSE.txt was not published." }

$cerPath = $null
if ($TestCertificate) {
    $PfxPath = Join-Path $OutDir 'test-certificate\Capta-signing.pfx'
    $passwordFile = Join-Path $OutDir 'test-certificate\password.txt'
    & (Join-Path $PSScriptRoot 'New-SigningCert.ps1') -FilesOnly -Folder (Split-Path $PfxPath) -PasswordFile $passwordFile
    $env:CAPTA_PFX_PASSWORD = [IO.File]::ReadAllText($passwordFile)
}
if ($PfxPath) {
    if (-not $env:CAPTA_PFX_PASSWORD) { throw 'Set CAPTA_PFX_PASSWORD to the certificate password.' }

    $signtool = @(
        Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue
        Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools\*\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue
    ) | Sort-Object { [version]($_.FullName -replace '.*\\bin\\(\d+\.\d+\.\d+\.\d+)\\.*', '$1') } -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe not found (needs the Windows SDK).' }
    Write-Host "== Signing with $($signtool.FullName)"

    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 `
        -ArgumentList $PfxPath, $env:CAPTA_PFX_PASSWORD, 'EphemeralKeySet'
    $keyFolder = Join-Path $env:APPDATA 'Microsoft\Crypto\Keys'
    $keysBefore = @(Get-ChildItem $keyFolder -File -Force -ErrorAction SilentlyContinue | ForEach-Object Name)
    Write-Host "Certificate: $($cert.Subject)  thumbprint $($cert.Thumbprint)"
    if ($cert.NotAfter -lt (Get-Date)) { throw 'The signing certificate has expired.' }

    foreach ($file in $ours) {
        $signed = $false
        foreach ($try in 1..3) {   # the timestamp server is a free public service and sometimes hiccups
            & $signtool.FullName sign /fd SHA256 /f $PfxPath /p $env:CAPTA_PFX_PASSWORD `
                /tr $TimestampUrl /td SHA256 /d 'Capta' $file.FullName
            if ($LASTEXITCODE -eq 0) { $signed = $true; break }
            Start-Sleep -Seconds (5 * $try)
        }
        if (-not $signed) { throw "Signing $($file.Name) failed." }
    }

    # signtool can leave a copy of the key in this user's profile. Remove it: only new ones, and only this certificate's.
    Add-Type -AssemblyName System.Core
    function Get-Modulus($rsa) { [BitConverter]::ToString($rsa.ExportParameters($false).Modulus) }
    $ownModulus = Get-Modulus ([Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert))
    foreach ($left in Get-ChildItem $keyFolder -File -Force -ErrorAction SilentlyContinue | Where-Object Name -notin $keysBefore) {
        $bytes = [IO.File]::ReadAllBytes($left.FullName)
        $keyName = [Text.Encoding]::Unicode.GetString($bytes, 44, [BitConverter]::ToInt32($bytes, 8)).TrimEnd([char]0)
        if (-not [Security.Cryptography.CngKey]::Exists($keyName)) { continue }
        $key = [Security.Cryptography.CngKey]::Open($keyName)
        if ($key.AlgorithmGroup.AlgorithmGroup -eq 'RSA' -and (Get-Modulus (New-Object Security.Cryptography.RSACng $key)) -eq $ownModulus) {
            $key.Delete()
            Write-Host '== Removed the copy of the key that signtool left'
        }
    }

    # The certificate is self-signed, so Windows reports it as "not trusted". That is expected.
    # What we check: signed by our certificate, and carries a timestamp.
    foreach ($file in $ours) {
        $sig = Get-AuthenticodeSignature $file.FullName
        if (-not $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
            throw "$($file.Name) is not signed by the release certificate."
        }
        if (-not $sig.TimeStamperCertificate) { throw "$($file.Name) has no timestamp." }
        Write-Host "Signed and timestamped: $($file.Name)"
    }

    $cerPath = Join-Path $OutDir 'Capta-signing.cer'
    [IO.File]::WriteAllBytes($cerPath, $cert.Export('Cert'))
} else {
    Write-Host '== No certificate given: leaving the build unsigned'
}

Write-Host '== Zipping'
$zip = Join-Path $OutDir "$name.zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Everything goes inside one "Capta-<version>-win-x64" folder, so unzipping doesn't scatter files.
# Entry names are written with "/" (what the zip format wants) whichever PowerShell runs this.
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem $stage -Recurse -File) {
        $entry = $name + '/' + $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }

Write-Host '== Checksums'
$lines = foreach ($f in @($zip, $cerPath) | Where-Object { $_ }) {
    $hash = (Get-FileHash $f -Algorithm SHA256).Hash.ToLower()
    "$hash  $(Split-Path $f -Leaf)"
}
# Plain LF text without a BOM, so `sha256sum -c` also reads it.
[IO.File]::WriteAllText((Join-Path $OutDir 'SHA256SUMS.txt'), (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))
$lines

Remove-Item $stage -Recurse -Force
if ($TestCertificate) { Remove-Item (Split-Path $PfxPath) -Recurse -Force }
Write-Host "== Done: $OutDir"
