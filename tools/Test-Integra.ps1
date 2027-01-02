<#
.SYNOPSIS
    What Integra does when Capta 1.2.0 is released: runs Integra's own install code (tools/integra) against the real,
    running Capta 1.1.5. For integra.yml; it installs and removes Capta, so it only runs on a GitHub runner.
.PARAMETER Integra
    A checkout of Integra.
.PARAMETER Releases
    A folder with 1.2.0 and 1.2.1, each holding the files Build-Release.ps1 makes.
.PARAMETER CatalogChange
    Also give Capta's catalog entry what the note to Integra proposes.
#>
param(
    [Parameter(Mandatory)][string]$Integra,
    [Parameter(Mandatory)][string]$Releases,
    [Parameter(Mandatory)][string]$Setup,
    [switch]$CatalogChange
)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This installs and removes Capta. It only runs on a GitHub runner.' }

Set-ItemProperty 'HKCU:\Control Panel\Keyboard' PrintScreenKeyForSnippingEnabled 0 -Type DWord
$env:CI = 'true'
$process = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
if ($process.ExitCode) { throw 'Capta 1.1.5 did not install.' }
$family = (Get-AppxPackage StephenStirling.Capta).PackageFamilyName
$state = "$env:LOCALAPPDATA\Packages\$family\LocalState"
function Wait-Log([string]$Pattern, [int]$Count = 1) {
    foreach ($i in 1..240) { if ((Test-Path "$state\capta.log") -and @(Select-String $Pattern "$state\capta.log").Count -ge $Count) { return }; Start-Sleep -Milliseconds 250 }
    throw "Capta 1.1.5 never logged: $Pattern"
}
Add-Type -Namespace Win -Name Keys -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, System.UIntPtr extra);'
Start-Process "shell:AppsFolder\$family!App"
Wait-Log 'Windows owns Print Screen'
Start-Sleep 3
foreach ($i in 1, 2) {
    foreach ($key in @(0x10, 0), @(0x2C, 0), @(0x2C, 2), @(0x10, 2)) { [Win.Keys]::keybd_event($key[0], 0, $key[1], [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }
    Wait-Log '\] Captured \d+x\d+' $i
    Start-Sleep 1
}
# A setting that isn't the default.
Start-Process powershell -ArgumentList '-NoProfile', '-File', "$PSScriptRoot\..\installer\Install-Capta.ps1", '-Step', 'Close' -Wait
Add-Type -AssemblyName System.Runtime.WindowsRuntime
[void][Windows.Management.Core.ApplicationDataManager, Windows.Management.Core, ContentType = WindowsRuntime]
$values = [Windows.Management.Core.ApplicationDataManager]::CreateForPackageFamily($family).LocalSettings.Values
[Collections.Generic.IDictionary[string, object]].GetProperty('Item').SetValue($values, $false, [object[]]@('AutoCopy'))
Start-Process "shell:AppsFolder\$family!App"
Wait-Log 'Loaded 2 recent captures'

$catalog = "$Integra\src\Integra\Assets\catalog.json"
if ($CatalogChange) {
    $text = [IO.File]::ReadAllText($catalog)
    $at = '"id": "capta",'
    if (-not $text.Contains($at)) { throw 'No Capta in the catalog.' }
    $add = '"runsInBackground": true, "backgroundLaunchArgs": "--startup", "uninstallCommand": "Capta.exe --uninstall-cleanup", "uninstallCommandSince": "1.2.0",'
    if (-not $text.Contains('"stopCommand": "Capta.exe --quit"')) { $add += ' "stopCommand": "Capta.exe --quit",' }
    [IO.File]::WriteAllText($catalog, $text.Replace($at, "$at $add"))
}
Copy-Item "$PSScriptRoot\integra\CaptaInIntegraTests.cs" "$Integra\tests\Integra.Tests\"
$env:INTEGRA_CATALOG = $catalog
$env:CAPTA_RELEASES = $Releases
$define = if (Test-Path "$Integra\src\Integra\Services\RunningApps.cs") { '-p:DefineConstants=INTEGRA_060' }
dotnet test "$Integra\tests\Integra.Tests" -c Release $define --filter 'FullyQualifiedName~CaptaInIntegraTests' --logger 'console;verbosity=detailed'
$failed = $LASTEXITCODE
foreach ($log in "$state\capta.log", "$env:LOCALAPPDATA\Capta\capta.log") { if (Test-Path $log) { "--- $log"; Get-Content $log -Tail 60 } }
exit $failed
