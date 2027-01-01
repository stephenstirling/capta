<#
.SYNOPSIS
    The steps behind Capta-Setup.exe (Build-SelfSigned.ps1 uses Close too). Capta is only ever asked to quit, never
    force-closed.

.PARAMETER Step
    Close   - ask the running Capta to quit (Capta.exe --quit) and wait. Exit 0 when it isn't running, 4 if it
              won't quit because it is recording, 5 if it won't because of markup that isn't kept, 6 if it is still
              running for another reason.
    Check   - exit 0 if this PC already trusts the release's certificate, 3 if it doesn't (needs nothing special).
    Trust   - add the release's certificate to this PC's Trusted People store (needs administrator).
    Install - install the bundle over any installed Capta, keeping its settings and Recent captures, and start it
              (runs as the user who ran setup). Exit 6 if Capta was started again meanwhile.
    Start   - start the installed Capta, when setup closed it and then couldn't go on.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Close', 'Check', 'Trust', 'Install', 'Start')][string]$Step,
    [string]$Folder,
    [string]$PackageName = 'StephenStirling.Capta',
    [int]$QuitSeconds = 20
)

$ErrorActionPreference = 'Stop'
$log = Join-Path $env:TEMP 'Capta-Setup.log'

# Setup can be started from a shell that left PowerShell 7's module folders in PSModulePath, which Windows
# PowerShell 5.1 then can't load its own modules from. Use the machine and user defaults.
$env:PSModulePath = (@([Environment]::GetEnvironmentVariable('PSModulePath', 'Machine'),
        [Environment]::GetEnvironmentVariable('PSModulePath', 'User')) | Where-Object { $_ }) -join ';'

# The running Capta of this package, for this user. Another program called Capta (a preview, a build from Visual
# Studio) has another folder and is left alone.
function Get-RunningCapta($Package) {
    $session = (Get-Process -Id $PID).SessionId
    Get-Process Capta -ErrorAction SilentlyContinue |
        Where-Object { $_.SessionId -eq $session -and $_.Path -and $_.Path.StartsWith("$($Package.InstallLocation)\", 'OrdinalIgnoreCase') }
}

# Starts the packaged app. Windows has no command that passes switches to one, so this asks the shell's own interface.
function Start-Capta($Package, [string]$Arguments = '') {
    if (-not ('CaptaSetup.Activator' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace CaptaSetup {
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out int processId);
    }
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManager { }
    public static class Activator {
        public static void Start(string id, string arguments) {
            int processId;
            ((IApplicationActivationManager)new ApplicationActivationManager()).ActivateApplication(id, arguments, 2, out processId);
        }
    }
}
'@
    }
    [CaptaSetup.Activator]::Start("$($Package.PackageFamilyName)!App", $Arguments)
}

# What Capta has written to its log after $From bytes.
function Read-NewLog([string]$Path, [long]$From) {
    if (-not (Test-Path $Path)) { return '' }
    $stream = New-Object IO.FileStream $Path, 'Open', 'Read', 'ReadWrite, Delete'
    try {
        if ($stream.Length -ge $From) { [void]$stream.Seek($From, 'Begin') }   # else the log was started over
        (New-Object IO.StreamReader $stream).ReadToEnd()
    }
    finally { $stream.Dispose() }
}

function Close-Capta {
    $package = Get-AppxPackage $PackageName
    if (-not $package -or -not (Get-RunningCapta $package)) { return 0 }
    $captaLog = Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState\capta.log"
    $from = if (Test-Path $captaLog) { (Get-Item $captaLog).Length } else { 0 }
    Start-Capta $package '--quit'
    $until = (Get-Date).AddSeconds($QuitSeconds)
    while (Get-RunningCapta $package) {
        # Capta says in its log why it stays open (Services/LaunchSwitches.cs); 1.1.4 already does for a recording.
        $new = Read-NewLog $captaLog $from
        if ($new.Contains('Ignoring --quit: a recording is in progress')) { return 4 }
        if ($new.Contains('Ignoring --quit: the editor has markup that is not kept')) { return 5 }
        if ((Get-Date) -gt $until) { return 6 }
        Start-Sleep -Milliseconds 200
    }
    return 0
}

try {
    if ($Step -eq 'Close') {
        $code = Close-Capta
        if ($code) { ('{0} [Close] Capta is still running (code {1})' -f (Get-Date -Format s), $code) | Add-Content -Path $log }
        exit $code
    }
    if ($Step -eq 'Start') {
        $package = Get-AppxPackage $PackageName
        if ($package -and -not (Get-RunningCapta $package)) { Start-Capta $package }
        exit 0
    }
    if ($Step -in 'Check', 'Trust') {
        # The certificate store directly (no Cert: drive, which isn't always available).
        $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path $Folder 'Capta.cer')
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('TrustedPeople', 'LocalMachine')
        if ($Step -eq 'Check') {
            # Reading the store needs no administrator. A release signed with the repository's one certificate is
            # trusted already after the first time, so setup then never asks for administrator approval.
            $store.Open('ReadOnly')
            try { $trusted = $store.Certificates.Find('FindByThumbprint', $certificate.Thumbprint, $false).Count -gt 0 } finally { $store.Close() }
            exit $(if ($trusted) { 0 } else { 3 })
        }
        $store.Open('ReadWrite')
        try { $store.Add($certificate) } finally { $store.Close() }
    }
    else {
        $installed = Get-AppxPackage $PackageName
        if ($installed -and (Get-RunningCapta $installed)) { exit 6 }
        if ($installed -and $installed.IsDevelopmentMode) {
            # A build from Visual Studio can't be updated by a package; removing it can keep its data.
            $installed | Remove-AppxPackage -PreserveApplicationData
        }
        # Over the installed version, newer or older. Removing it first would delete its settings and Recent captures.
        # Without a Force...Shutdown switch Windows refuses while Capta runs; it doesn't close it.
        Add-AppxPackage -Path (Join-Path $Folder 'Capta.msixbundle') -ForceUpdateFromAnyVersion
        $package = Get-AppxPackage $PackageName
        if (-not $package) { throw 'Capta is not installed after Add-AppxPackage.' }
        if (-not $env:CI) { Start-Capta $package }
    }
}
catch {
    ('{0} [{1}] {2}' -f (Get-Date -Format s), $Step, ($_ | Out-String)) | Add-Content -Path $log
    exit 1
}
