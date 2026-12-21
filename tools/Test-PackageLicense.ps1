<#
.SYNOPSIS
  Fails unless every app package in a Capta .msixbundle carries LICENSE.txt (the MIT licence), so the setup program
  installs the licence with Capta. Used by the release workflow and by tools/selfsign/Build-SelfSigned.ps1.
#>
param([Parameter(Mandatory)][string]$Bundle)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$outer = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Bundle))
try {
    # The app packages, one per processor type; resource packages (icon sizes such as _scale-100) hold no app files.
    $packages = @($outer.Entries | Where-Object { $_.FullName -match '_(x64|x86|arm64)\.msix$' })
    if ($packages.Count -eq 0) { throw "$Bundle holds no app packages." }
    foreach ($entry in $packages) {
        $stream = $entry.Open()
        $memory = New-Object IO.MemoryStream
        try { $stream.CopyTo($memory) } finally { $stream.Dispose() }
        $inner = New-Object IO.Compression.ZipArchive($memory, [IO.Compression.ZipArchiveMode]::Read)
        try {
            if (-not ($inner.Entries | Where-Object FullName -eq 'LICENSE.txt')) { throw "Capta's LICENSE.txt is missing from $($entry.FullName)." }
        } finally { $inner.Dispose(); $memory.Dispose() }
        Write-Host "LICENSE.txt is in $($entry.FullName)"
    }
} finally { $outer.Dispose() }
