<#
.SYNOPSIS
    Installs the real Capta 1.1.x, gives it settings, shortcuts, captures and a startup choice, then starts the plain
    program and checks that everything came over. For move.yml.

.DESCRIPTION
    It takes over the screen, keyboard and mouse and installs and removes Capta, so it only runs on a GitHub runner.
    Runs in Windows PowerShell, which can read Windows' package settings.

.PARAMETER Case
    On, Off, OffInWindows - the old Capta's startup choice, with the whole move, a capture and the backup's end.
    Recording             - the old Capta is recording, so the move must refuse and change nothing.
#>
param(
    [Parameter(Mandatory)][ValidateSet('On', 'Off', 'OffInWindows', 'Recording')][string]$Case,
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$Program,
    [Parameter(Mandatory)][string]$OutputDir
)

$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This installs and removes Capta and takes over the screen. It only runs on a GitHub runner.' }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, System.Runtime.WindowsRuntime, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Input {
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    public static void Press(params byte[] keys) {
        foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(50);
        for (int i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, 2, UIntPtr.Zero);
    }
    public static void Move(int x, int y) {
        mouse_event(0x8001, (x * 65536 + 32768) / GetSystemMetrics(0), (y * 65536 + 32768) / GetSystemMetrics(1), 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
    }
    public static void DoubleClick(int x, int y) {
        Move(x, y);
        for (int i = 0; i < 2; i++) { mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); }
    }
    public static void Drag(int x1, int y1, int x2, int y2) {
        Move(x1, y1); mouse_event(2, 0, 0, 0, UIntPtr.Zero);
        for (int i = 1; i <= 10; i++) Move(x1 + (x2 - x1) * i / 10, y1 + (y2 - y1) * i / 10);
        mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }
}
'@

$family = 'StephenStirling.Capta_pj0sf924kbv0r'
$state = "$env:LOCALAPPDATA\Packages\$family\LocalState"
$new = "$env:LOCALAPPDATA\Capta"
$exe = "$Program\Capta.exe"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$taskKey = "HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\$family\CaptaStartup"

function Assert($Condition, [string]$What) {
    if (-not $Condition) { throw "FAILED: $What" }
    Write-Host "ok: $What"
}
function Wait-For([scriptblock]$Condition, [string]$What, [int]$Seconds = 40) {
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) { if (& $Condition) { Write-Host "ok: $What"; return }; Start-Sleep -Milliseconds 250 }
    throw "FAILED after $Seconds s: $What"
}
function Test-Log([string]$Log, [string]$Pattern) { (Test-Path $Log) -and [bool](Select-String $Pattern $Log) }
function Save-Screen([string]$Name) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bitmap).CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
    $bitmap.Save("$OutputDir\$Case-$Name.png"); $bitmap.Dispose()
}
function Get-OldValues {
    [void][Windows.Management.Core.ApplicationDataManager, Windows.Management.Core, ContentType = WindowsRuntime]
    , [Windows.Management.Core.ApplicationDataManager]::CreateForPackageFamily($family).LocalSettings.Values   # the collection, not its items
}
function Get-Hashes([string]$Folder) {
    Get-ChildItem $Folder -File | Where-Object Extension -ne '.tmp' | Sort-Object Name | ForEach-Object { "$($_.Name) $((Get-FileHash $_.FullName).Hash)" }
}
# A button in any window, as a screen reader finds it. Capta's cards are left out of screenshots, so a picture can't show them.
function Get-CaptaWindows {
    foreach ($id in (Get-Process Capta).Id) {
        [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $id)))
    }
}
function Find-Button([string]$Name) {
    $condition = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $Name)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)))
    foreach ($window in Get-CaptaWindows) { $found = $window.FindFirst('Descendants', $condition); if ($found) { return $found } }
}
function Get-StartupEntry { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Capta }   # a runner may have no Run key at all
function Start-Old { Start-Process "shell:AppsFolder\$family!App" }
function Stop-New { Start-Process $exe '--quit' -Wait; Wait-For { -not (Get-Process Capta -ErrorAction SilentlyContinue) } 'the new Capta quits with --quit' }

try {
    Set-ItemProperty 'HKCU:\Control Panel\Keyboard' PrintScreenKeyForSnippingEnabled 0 -Type DWord
    $env:CI = 'true'   # setup doesn't start Capta
    $process = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    Assert ($process.ExitCode -eq 0) 'the old setup installs'
    Write-Host "Old: $((Get-AppxPackage StephenStirling.Capta).PackageFullName)"

    # One run of the old Capta, with two real captures, so its own settings, history and startup task exist.
    Start-Old
    Wait-For { Test-Log "$state\capta.log" 'Windows owns Print Screen' } 'the old Capta starts' 60
    Start-Sleep 3
    foreach ($i in 1, 2) {
        [Input]::Press(0x10, 0x2C)
        Wait-For { @(Select-String '\] Captured \d+x\d+' "$state\capta.log").Count -ge $i } "the old Capta takes capture $i"
        Start-Sleep 1
    }
    Wait-For { (Get-ChildItem "$state\Recent\*.png" -ErrorAction SilentlyContinue).Count -eq 2 } 'both are in its Recent captures'

    if ($Case -eq 'Recording') {
        $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        [Input]::Press(0x11, 0x2C)
        Wait-For { Test-Log "$state\capta.log" 'showing overlay' } 'the recording overlay opens'
        Start-Sleep 2
        [Input]::Drag([int]($screen.Width / 8), [int]($screen.Height * 0.25), [int]($screen.Width * 0.8), [int]($screen.Height * 0.6))
        Start-Sleep 1
        [Input]::DoubleClick([int]($screen.Width / 2), [int]($screen.Height * 0.45))
        Wait-For { Test-Log "$state\capta.log" '\] Recording \d+x\d+ to' } 'the old Capta records'
        $old = (Get-Process Capta).Id
        $mover = Start-Process $exe -PassThru
        Wait-For { Test-Log "$new\capta.log" 'Move from 1.1: Refused \(Recording\)' } 'the new Capta refuses to move'
        Start-Sleep 2
        Save-Screen 'refused'
        Stop-Process -Id $mover.Id   # its message is waiting for OK
        Assert ((Get-Process Capta).Id -eq $old) 'the old Capta is still running'
        Assert (-not (Test-Path "$new\settings.json")) 'nothing was moved'
        Assert (-not (Get-StartupEntry)) 'no startup entry was added'
        [Input]::Press(0x11, 0x2C)
        Wait-For { Test-Log "$state\capta.log" '\] Recorded \d+x\d+' } 'the recording finishes normally'
        Wait-For { (Get-ChildItem "$state\Recent\*.png").Count -eq 3 } 'it is in Recent captures'   # until then it still counts as recording
        # And now it may move.
        Start-Process $exe
        Wait-For { Test-Log "$new\capta.log" 'The old Capta was removed' } 'the next start moves' 60
        Wait-For { (Get-ChildItem "$new\Recent\*.png").Count -ge 3 } 'the recording is in Recent captures too'
        return
    }

    # It quits, and gets settings of every kind, all different from the defaults.
    Start-Process powershell -ArgumentList '-NoProfile', '-File', "$PSScriptRoot\..\installer\Install-Capta.ps1", '-Step', 'Close' -Wait
    Wait-For { -not (Get-Process Capta -ErrorAction SilentlyContinue) } 'the old Capta quits'
    $wanted = @{
        'AutoCopy' = $false; 'CopyForChat' = $true; 'CaptureDelaySeconds' = 3; 'Theme' = 2; 'SdrWhiteNits' = [double]240; 'RollOff' = 1
        'HdrHandling' = 2; 'CaptureFolder' = "$env:USERPROFILE\Pictures\Caf$([char]0xE9) captures"; 'LastRegion' = '10,20,300,200'
        'Shortcut.FullScreen' = 'CS:124'; 'Shortcut.GrabText' = 'C:125'; 'FirstRunDone' = $true; 'CheckForUpdates' = $false
    }
    $values = Get-OldValues
    $item = [Collections.Generic.IDictionary[string, object]].GetProperty('Item')
    foreach ($key in $wanted.Keys) { $item.SetValue($values, $wanted[$key], [object[]]@($key)) }
    $expected = @{}
    foreach ($pair in $values) { $expected[$pair.Key] = $pair.Value }
    Write-Host "The old Capta has $($expected.Count) settings"
    Assert ($expected.Count -gt $wanted.Count) 'the old Capta wrote settings of its own too'
    $hashes = @(Get-Hashes "$state\Recent")
    Assert ((Get-ItemProperty $taskKey).State -eq 2) 'its startup task is on, stored where the new Capta reads it'
    if ($Case -ne 'On') { Set-ItemProperty $taskKey State $(if ($Case -eq 'Off') { 0 } else { 1 }) -Type DWord }

    # Running again, with those settings: the new Capta must close it by itself.
    Start-Old
    Wait-For { @(Select-String 'Loaded 2 recent captures' "$state\capta.log").Count -ge 1 } 'the old Capta runs again'
    Start-Sleep 2
    $old = Get-Process Capta
    Start-Process $exe -WorkingDirectory $env:SystemRoot   # as Windows starts it at sign-in
    Wait-For { Test-Log "$new\capta.log" 'Move from 1.1: Moved' } 'the new Capta moves the data' 60
    Assert $old.HasExited 'the old Capta quit'
    Wait-For { Test-Log "$new\capta.log" 'The old Capta was removed' } 'the old Capta is removed' 60
    Assert (-not (Get-AppxPackage StephenStirling.Capta)) 'the old package is gone'
    Assert (-not (Test-Path "$state\Recent")) 'so is its folder'
    Assert ((Get-Process Capta).Path -eq $exe) 'the new Capta is running'
    Assert (Test-Log "$new\capta.log" 'Loaded 2 recent captures') 'it opens both Recent captures'
    Assert (Test-Log "$new\capta.log" 'Tray icon and Print Screen hook installed') 'its tray icon and Print Screen work'

    foreach ($place in $new, "$new\from-1.1") {
        $json = Get-Content "$place\settings.json" -Raw -Encoding UTF8 | ConvertFrom-Json
        $wrong = @($expected.Keys | Where-Object { $json.$_ -cne $expected[$_] -and $_ -notin 'LastUpdateCheck', 'ToolbarMode' })
        Assert ($wrong.Count -eq 0) "all $($expected.Count) settings and shortcuts are in $place $($wrong -join ', ')"
        $files = @(Get-Hashes "$place\Recent")
        Assert (-not (Compare-Object $hashes $files)) "all $($hashes.Count) history files are identical in $place\Recent"
    }
    $entry = (Get-StartupEntry)
    if ($Case -eq 'On') { Assert ($entry -eq "`"$exe`" --startup") 'it still starts with Windows' }
    else { Assert (-not $entry) 'it still does not start with Windows' }

    # A capture with the moved shortcut, Ctrl+Shift+F13 in place of Shift+PrtSc (software may press F13, not F9). The
    # runner's Windows refuses a capture without its border, so the card about that must appear, once.
    [Input]::Press(0x11, 0x10, 0x7C)
    Wait-For { Test-Log "$new\capta.log" '\] Captured \d+x\d+' } 'the new Capta takes a capture with the moved shortcut'
    Wait-For { (Get-Content "$new\move.json" -Raw | ConvertFrom-Json).TookCapture } 'the capture is noted'
    Start-Sleep 2
    $border = (Select-String 'Capturing without a border: (\w+)' "$new\capta.log").Matches[0].Groups[1].Value
    $told = @(Select-String 'telling the user once' "$new\capta.log").Count
    Write-Host "Border: $border, told $told time(s)"
    Assert ($told -eq [int]($border -like 'Denied*')) 'people are told only when Windows refuses'
    if ($told) {
        $button = Find-Button 'Open Windows setting'
        Assert $button 'the border card is on screen, with its button'
        Save-Screen 'border-card'
        $at = $button.Current.BoundingRectangle
        $onScreen = @(Get-CaptaWindows | Where-Object { -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.BoundingRectangle })
        Write-Host "Button: $at; windows: $($onScreen -join ' | ')"
        Assert ($onScreen.Count -ge 2) 'the capture card is still up too'
        Assert (@($onScreen | Where-Object { $_.Contains($at) }).Count -eq 1) 'and it does not cover the border card'
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-For { Get-Process SystemSettings -ErrorAction SilentlyContinue } 'its button opens Windows Settings'
        Start-Sleep 4
        Save-Screen 'windows-setting'
        Assert (-not (Find-Button 'Open Windows setting')) 'the card closes'
        Get-Process SystemSettings | Stop-Process
    }

    # A second start: everything stays, the backup too, and the card doesn't come back.
    Stop-New
    Start-Process $exe
    Wait-For { @(Select-String 'Tray icon and Print Screen hook' "$new\capta.log").Count -eq 2 } 'the new Capta starts again'
    Start-Sleep 3
    [Input]::Press(0x11, 0x10, 0x7C)
    Wait-For { @(Select-String '\] Captured \d+x\d+' "$new\capta.log").Count -eq 2 } 'it takes another capture'
    Start-Sleep 2
    Assert (@(Select-String 'telling the user once' "$new\capta.log").Count -eq $told) 'the border card is not shown again'
    Assert (Test-Path "$new\from-1.1\settings.json") 'the backup is still there'
    Assert ((Get-Content "$new\settings.json" -Raw | ConvertFrom-Json).'Shortcut.FullScreen' -eq 'CS:124') 'the settings are still there'

    # Two weeks later.
    Stop-New
    $move = Get-Content "$new\move.json" -Raw | ConvertFrom-Json
    $move.MovedAt = (Get-Date).AddDays(-15).ToString('o')
    [IO.File]::WriteAllText("$new\move.json", ($move | ConvertTo-Json))
    Start-Process $exe
    Wait-For { -not (Test-Path "$new\from-1.1") } 'the backup goes once the new Capta has worked for two weeks'
    Assert ((Get-ChildItem "$new\Recent\*.png").Count -eq 4) 'Recent captures are still there'
    Assert (-not (Select-String '\[ERROR\]' "$new\capta.log")) 'no errors in its log'

    Stop-New
    Start-Process $exe '--uninstall-cleanup' -Wait
    Assert (-not (Get-StartupEntry)) 'uninstalling removes the startup entry'
}
catch {
    Save-Screen 'failed'
    throw
}
finally {
    foreach ($log in "$state\capta.log", "$new\capta.log") {
        if (Test-Path $log) {
            Write-Host "--- $log"; Get-Content $log | Select-Object -Last 60 | Write-Host
            Copy-Item $log "$OutputDir\$Case-$(if ($log.StartsWith($new)) { 'new' } else { 'old' }).log"
        }
    }
}
