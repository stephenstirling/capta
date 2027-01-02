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
    PowerLoss             - the move is cut off at each step, by ending Capta and by pulling its disk away, then started again.
    GoBack, GoBackOn      - after the move, Settings' "Go back" returns everything to a newly installed 1.1.x; with
                            startup off and on.
    Preview               - Capta Preview runs beside the old Capta and leaves all of it alone. -Program is the preview.
#>
param(
    [Parameter(Mandatory)][ValidateSet('On', 'Off', 'OffInWindows', 'Recording', 'PowerLoss', 'GoBack', 'GoBackOn', 'Preview')][string]$Case,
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
# The old Capta's settings, after changing the given ones. Closed at once: while anything holds them, Windows can't install
# the old Capta again.
function Get-OldValues([hashtable]$Change = @{}) {
    [void][Windows.Management.Core.ApplicationDataManager, Windows.Management.Core, ContentType = WindowsRuntime]
    $data = [Windows.Management.Core.ApplicationDataManager]::CreateForPackageFamily($family)
    try {
        $values = $data.LocalSettings.Values
        $item = [Collections.Generic.IDictionary[string, object]].GetProperty('Item')
        foreach ($key in $Change.Keys) { $item.SetValue($values, $Change[$key], [object[]]@($key)) }
        $copy = @{}
        foreach ($pair in $values) { $copy[$pair.Key] = $pair.Value }
        $copy
    }
    finally { [void][IDisposable].GetMethod('Dispose').Invoke($data, $null) }
}
function Get-Hashes([string]$Folder) {
    Get-ChildItem $Folder -File | Where-Object Extension -ne '.tmp' | Sort-Object Name | ForEach-Object { "$($_.Name) $((Get-FileHash $_.FullName).Hash)" }
}
# A button in any window, as a screen reader finds it. Capta's cards are left out of screenshots, so a picture can't show them.
function Get-CaptaWindows {
    foreach ($id in (Get-Process Capta, CaptaPreview -ErrorAction SilentlyContinue).Id) {
        [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $id)))
    }
}
function Find-Button([string]$Name) {
    $condition = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $Name)),
        (New-Object Windows.Automation.OrCondition(
            (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button)),
            (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Hyperlink)))))
    foreach ($window in Get-CaptaWindows) { $found = $window.FindFirst('Descendants', $condition); if ($found) { return $found } }
}
function Get-StartupEntry { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Capta }   # a runner may have no Run key at all
function Invoke-Button([string]$Name, [int]$Seconds = 15) {
    $until = (Get-Date).AddSeconds($Seconds)
    while (-not ($button = Find-Button $Name)) {
        if ((Get-Date) -gt $until) {
            foreach ($window in Get-CaptaWindows) { Write-Host "Window '$($window.Current.Name)' $($window.Current.BoundingRectangle): $(@($window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ')" }
            throw "FAILED: no button $Name"
        }
        Start-Sleep -Milliseconds 300
    }
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Write-Host "ok: pressed $Name"
}
function Invoke-MessageBox([string]$Text, [string]$Button) {
    # Windows' own message box: the right one, and it has to go. Its buttons only take a click while it is in front.
    $isBox = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')   # not $condition: Wait-For has one
    $find = { foreach ($window in Get-CaptaWindows) { if ($window.Current.ClassName -eq '#32770') { return $window }; $box = $window.FindFirst('Children', $isBox); if ($box) { return $box } } }
    Wait-For { & $find } 'a message box opens'
    $said = @((& $find).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' '
    Assert ($said.Contains($Text)) "it says '$Text' ($($said -replace '\s+', ' '))"
    $presses = 0
    $until = (Get-Date).AddSeconds(15)
    while ($box = & $find) {
        if ((Get-Date) -gt $until) { throw "FAILED: the message box did not close with $Button" }
        $presses++
        try { $box.SetFocus(); (Find-Button $Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() } catch { }   # it may just have gone
        Start-Sleep -Milliseconds 500
    }
    Write-Host "ok: $Button closes it (presses: $presses)"
}
function Test-Settings([string]$Place) {
    $json = Get-Content "$Place\settings.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $wrong = @($expected.Keys | Where-Object { $json.$_ -cne $expected[$_] -and $_ -notin 'LastUpdateCheck', 'ToolbarMode' })
    Assert ($wrong.Count -eq 0) "all $($expected.Count) settings and shortcuts are in $Place $($wrong -join ', ')"
}
function Test-History([string]$Place) {
    Assert (-not (Compare-Object $hashes @(Get-Hashes $Place))) "all $($hashes.Count) history files are identical in $Place"
}
(New-Object -ComObject Shell.Application).MinimizeAll()   # the runner's terminal would cover Capta's windows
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
    $expected = Get-OldValues -Change $wanted
    Write-Host "The old Capta has $($expected.Count) settings"
    Assert ($expected.Count -gt $wanted.Count) 'the old Capta wrote settings of its own too'
    $hashes = @(Get-Hashes "$state\Recent")
    Assert ((Get-ItemProperty $taskKey).State -eq 2) 'its startup task is on, stored where the new Capta reads it'
    if ($Case -in 'Off', 'OffInWindows', 'GoBack') { Set-ItemProperty $taskKey State $(if ($Case -eq 'OffInWindows') { 1 } else { 0 }) -Type DWord }

    if ($Case -eq 'Preview') {
        $run = Get-StartupEntry
        Start-Old
        Wait-For { @(Select-String 'Loaded 2 recent captures' "$state\capta.log").Count -ge 1 } 'the old Capta runs'
        $old = Get-Process Capta
        $own = "$env:LOCALAPPDATA\Capta Preview"
        Start-Process "$Program\CaptaPreview.exe"
        Wait-For { Test-Log "$own\capta.log" 'Preview: tray icon, no shortcuts' } 'the preview starts'
        Start-Sleep 5
        Save-Screen 'preview'
        Assert (Find-Button 'Startup & shortcuts') 'and shows its toolbar'
        Assert ((Get-Process CaptaPreview) -and -not $old.HasExited) 'both are running'
        $before = @(Select-String '\] Captured \d+x\d+' "$state\capta.log").Count
        [Input]::Press(0x11, 0x10, 0x7C)   # the old Capta's own shortcut for a full-screen capture
        Wait-For { @(Select-String '\] Captured \d+x\d+' "$state\capta.log").Count -eq $before + 1 } 'a shortcut still goes to the old Capta'
        Start-Sleep 2
        Assert (-not (Test-Log "$own\capta.log" 'Captured|Hotkey')) 'and not to the preview'
        foreach ($switch in '--register', '--startup') { Start-Process "$Program\CaptaPreview.exe" $switch; Start-Sleep 2 }
        Assert (-not (Test-Path $new)) 'the preview does not use the folder of the real Capta'
        Assert ((Get-StartupEntry) -eq $run) 'nor its startup entry'
        Assert ((Get-ItemProperty $taskKey).State -eq 2) 'nor the startup task'
        Assert (Get-AppxPackage StephenStirling.Capta) 'nor does it move or remove the old Capta'
        $values = Get-OldValues
        Assert (@($wanted.Keys | Where-Object { $values[$_] -cne $wanted[$_] }).Count -eq 0) 'the settings of the old Capta are as they were'
        Assert (-not (Select-String '\[ERROR\]' "$own\capta.log")) 'no errors in its log'
        Start-Process "$Program\CaptaPreview.exe" '--quit' -Wait
        Wait-For { -not (Get-Process CaptaPreview -ErrorAction SilentlyContinue) } 'the preview quits'
        Assert (-not $old.HasExited) 'the old Capta keeps running'
        return
    }

    if ($Case -eq 'PowerLoss') {
        # More history, so that the steps take long enough to be hit, and a disk for the new Capta's folder that can be
        # pulled away with what Windows had not written to it yet, which is what a power loss does.
        $bytes = New-Object byte[] 60MB
        foreach ($i in 1..6) { (New-Object Random $i).NextBytes($bytes); [IO.File]::WriteAllBytes("$state\Recent\$i.png", $bytes) }
        $hashes = @(Get-Hashes "$state\Recent")
        $vhd = "$env:RUNNER_TEMP\capta.vhdx"
        function Invoke-DiskPart([string[]]$Lines) {
            [IO.File]::WriteAllLines("$env:RUNNER_TEMP\disk.txt", $Lines)
            $said = diskpart /s "$env:RUNNER_TEMP\disk.txt"
            if ($LASTEXITCODE) { throw "diskpart: $said" }
        }
        Invoke-DiskPart "create vdisk file=`"$vhd`" maximum=4000 type=expandable", "select vdisk file=`"$vhd`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick', 'assign letter=V'
        # diskpart takes seconds; this detaches the disk at once.
        Add-Type -TypeDefinition @'
using System; using System.ComponentModel; using System.Runtime.InteropServices;
public static class Disk {
    [StructLayout(LayoutKind.Sequential)] struct StorageType { public uint Device; public Guid Vendor; }
    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode)] static extern int OpenVirtualDisk(ref StorageType type, string path, uint access, uint flags, IntPtr parameters, out IntPtr handle);
    [DllImport("virtdisk.dll")] static extern int DetachVirtualDisk(IntPtr handle, uint flags, uint providerFlags);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    static IntPtr handle;
    // Waits until a file is there and, past the given length, has the text; then ends Capta, or first pulls the disk, at
    // once. It never locks the file. False when it took too long.
    public static bool Cut(string path, string text, long from, System.Diagnostics.Process capta, bool pull, int seconds) {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!Has(path, text, from)) {
            if (watch.Elapsed.TotalSeconds > seconds) return false;
            System.Threading.Thread.Sleep(1);
        }
        if (pull) Pull();
        if (!capta.HasExited) capta.Kill();
        capta.WaitForExit();
        return true;
    }
    static bool Has(string path, string text, long from) {
        if (!System.IO.File.Exists(path)) return false;
        if (text == null) return true;
        try {
            using (var file = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete)) {
                if (file.Length < from) return false;
                file.Seek(from, System.IO.SeekOrigin.Begin);
                return new System.IO.StreamReader(file).ReadToEnd().Contains(text);
            }
        }
        catch (System.IO.IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    public static void Open(string path) {
        var type = new StorageType { Device = 3, Vendor = new Guid("EC984AEC-A0F9-47e9-901F-71415A66345B") };
        var error = OpenVirtualDisk(ref type, path, 0x00040000, 0, IntPtr.Zero, out handle);
        if (error != 0) throw new Win32Exception(error);
    }
    public static void Pull() {
        var error = DetachVirtualDisk(handle, 0, 0);
        CloseHandle(handle);
        if (error != 0) throw new Win32Exception(error);
    }
}
'@
        cmd /c mklink /J "$new" 'V:\' | Out-Null
        function Test-OldIntact([string]$When) {
            $values = Get-OldValues
            Assert (Get-AppxPackage StephenStirling.Capta) "$When, the old Capta is still installed"
            Assert (@($expected.Keys | Where-Object { $values[$_] -cne $expected[$_] }).Count -eq 0) '  with its settings'
            Test-History "$state\Recent"
        }
        $steps = [ordered]@{
            'while the backup is written'    = "$new\from-1.1.tmp\Recent\3.png", $null
            'when the backup is complete'    = "$new\from-1.1\backup.json", $null
            'while the history is copied'    = "$new\Recent.tmp\3.png", $null
            'when the settings are written'  = "$new\settings.json", $null
            'right after the move'           = "$new\move.json", '"Moved"'
        }
        foreach ($pull in $false, $true) {
            foreach ($step in $steps.Keys) {
                Get-ChildItem $new -Force -Exclude 'System Volume Information', '$RECYCLE.BIN' | Remove-Item -Recurse -Force
                Remove-ItemProperty $runKey Capta -ErrorAction SilentlyContinue
                if ($pull) { [Disk]::Open($vhd) }
                $process = Start-Process $exe -PassThru
                $file, $text = $steps[$step]
                if (-not [Disk]::Cut($file, $(if ($text) { $text } else { [NullString]::Value }), 0, $process, $pull, 40)) { throw "FAILED: never reached: $step" }
                if ($pull) { Invoke-DiskPart "select vdisk file=`"$vhd`"", 'attach vdisk'; Wait-For { Test-Path 'V:\' } 'the disk is back' }
                $left = (Get-ChildItem $new -Name) -join ', '
                Write-Host "--- $(if ($pull) { 'Disk pulled' } else { 'Capta ended' }) $step. Left: $left"
                $early = $step -in 'while the backup is written', 'when the backup is complete', 'while the history is copied'
                Assert (-not ($early -and (Test-Path "$new\settings.json"))) 'it was cut off before everything was copied'
                Test-OldIntact $step
                $from = if (Test-Path "$new\capta.log") { (Get-Item "$new\capta.log").Length } else { 0 }
                $again = Start-Process $exe -PassThru
                # Ended at once, before it removes the old one, which the next round needs.
                if (-not [Disk]::Cut("$new\capta.log", 'Move from 1.1: ', $from, $again, $false, 40)) { throw 'FAILED: the next start never finished the move' }
                $state_ = Get-Content "$new\move.json" -Raw | ConvertFrom-Json
                if ($state_.Removing -or $state_.OldRemoved) { throw 'The test was too slow: Capta was already removing the old one' }
                Assert ($state_.Stage -eq 'Moved') 'the next start finishes the move'
                foreach ($place in $new, "$new\from-1.1") { Test-Settings $place; Test-History "$place\Recent" }
                Assert ((Get-StartupEntry) -eq "`"$exe`" --startup") 'and it starts with Windows, as before'
            }
        }
        # Cut off while the old one is being removed: Windows may or may not finish that.
        $process = Start-Process $exe -PassThru
        Wait-For { (Get-Content "$new\capta.log" | Select-Object -Last 8 | Select-String 'Tray icon') } 'it starts'
        Start-Sleep -Milliseconds 900
        $process.Kill(); $process.WaitForExit()
        Write-Host "The old package is $(if (Get-AppxPackage StephenStirling.Capta) { 'still there' } else { 'gone' })"
        Start-Process $exe
        Wait-For { (Get-Content "$new\move.json" -Raw | ConvertFrom-Json).OldRemoved } 'the next start finishes removing the old Capta' 90
        Assert (-not (Get-AppxPackage StephenStirling.Capta)) 'the old package is gone'
        Test-Settings "$new\from-1.1"; Test-History "$new\from-1.1\Recent"
        return
    }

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

    foreach ($place in $new, "$new\from-1.1") { Test-Settings $place; Test-History "$place\Recent" }
    $entry = (Get-StartupEntry)
    if ($Case -in 'On', 'GoBackOn') { Assert ($entry -eq "`"$exe`" --startup") 'it still starts with Windows' }
    else { Assert (-not $entry) 'it still does not start with Windows' }

    if ($Case -like 'GoBack*') {
        [Input]::Press(0x11, 0x10, 0x7C)
        Wait-For { Test-Log "$new\capta.log" '\] Captured \d+x\d+' } 'the new Capta takes a capture'
        Wait-For { (Get-ChildItem "$new\Recent\*.png").Count -eq 3 } 'it is in Recent captures'
        Start-Process $exe   # shows the toolbar, which has the Settings button
        Invoke-Button 'Startup & shortcuts'
        Invoke-Button "Go back$([char]0x2026)"
        Start-Sleep 2; Save-Screen 'go-back-first'
        Invoke-MessageBox 'First install Capta 1.1.5' 'No'   # it offers the page
        Assert (Get-Process Capta) 'the new Capta goes on'
        $process = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
        # Setup's exit code is 0 even when Windows refuses the package, so look for the package itself.
        if (-not (Get-AppxPackage StephenStirling.Capta)) { Get-Content "$env:TEMP\Capta-Setup.log" -ErrorAction SilentlyContinue | Out-String | Write-Host }
        Assert ($process.ExitCode -eq 0 -and (Get-AppxPackage StephenStirling.Capta)) 'the old setup installs beside it'
        Invoke-Button "Go back$([char]0x2026)"
        Start-Sleep 2; Save-Screen 'go-back'
        Invoke-MessageBox 'Go back to Capta 1.1?' 'Yes'
        Wait-For { Test-Log "$state\capta.log" 'Loaded 2 recent captures' } 'the old Capta runs, with its Recent captures' 60
        Wait-For { -not (Get-Process Capta | Where-Object Path -eq $exe) } 'the new one has quit'
        $values = Get-OldValues
        $wrong = @($expected.Keys | Where-Object { $values[$_] -cne $expected[$_] -and $_ -notin 'LastUpdateCheck', 'ToolbarMode' })
        Assert ($wrong.Count -eq 0) "the old Capta has all $($expected.Count) settings and shortcuts $($wrong -join ', ')"
        Test-History "$state\Recent"
        Start-Sleep 5
        Assert ((Get-ItemProperty $taskKey).State -eq $(if ($Case -eq 'GoBackOn') { 2 } else { 0 })) 'its startup choice is as before'
        Assert (-not (Get-StartupEntry)) 'the new one does not start with Windows'
        Assert ((Get-ChildItem "$new\before-going-back-*\Recent\*.png").Count -eq 3) 'the captures since the update are kept'
        $old = Get-Process Capta
        foreach ($switch in '--register', '--startup') {   # Integra updating it, or a start at sign-in
            $process = Start-Process $exe $switch -PassThru
            Assert ($process.WaitForExit(20000)) "the new one with $switch ends by itself"
        }
        Start-Sleep 3
        Assert (-not $old.HasExited -and (Get-AppxPackage StephenStirling.Capta)) 'an update of the new one does not undo it'
        [Input]::Press(0x11, 0x10, 0x7C)
        Wait-For { Test-Log "$state\capta.log" '\] Captured \d+x\d+' } 'the old Capta captures with its own shortcut'
        return
    }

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
