<#
.SYNOPSIS
    Takes captures and a recording with the installed Capta and measures colors, video and memory. For compare.yml.

.DESCRIPTION
    Fills the screen with known colors, presses Capta's shortcuts and reads what Capta wrote. It takes over the screen,
    keyboard and mouse, so it only runs on a GitHub runner.
#>
param(
    [Parameter(Mandatory)][string]$Label,
    [Parameter(Mandatory)][string]$OutputDir,
    [int]$Captures = 12,
    [int]$RecordSeconds = 6
)

$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This takes over the screen, keyboard and mouse. It only runs on a GitHub runner.' }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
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
    public static void Move(int x, int y) {   // real movement: SetCursorPos alone isn't input that XAML sees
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

$package = Get-AppxPackage StephenStirling.Capta
if (-not $package) { throw 'Capta is not installed.' }
$state = "$env:LOCALAPPDATA\Packages\$($package.PackageFamilyName)\LocalState"
$log = "$state\capta.log"
function Wait-Log([string]$Pattern, [int]$Count, [int]$Seconds) {
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) {
        if ((Test-Path $log) -and @(Select-String $Pattern $log).Count -ge $Count) { return }
        Start-Sleep -Milliseconds 200
    }
    Get-Content $log | Write-Host
    throw "Capta's log never showed: $Pattern ($Count times)"
}
function Get-MemoryMB { $p = Get-Process Capta; $p.Refresh(); [math]::Round($p.PrivateMemorySize64 / 1MB, 1) }

# Known colors over the whole screen, with a small moving square so a recording has something to record.
$colors = '000000', 'FFFFFF', '808080', 'FF0000', '00FF00', '0000FF', 'FFB547', '123456', 'C0C0C0', '010203', 'FDFEFF', '7F3FBF', '2E8B57', '404040', 'F5DEB3', '00CED1'
$pattern = {
    param($colors)
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $form = New-Object Windows.Forms.Form
    $form.FormBorderStyle = 'None'; $form.TopMost = $true; $form.StartPosition = 'Manual'; $form.ShowInTaskbar = $false
    $form.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $w = $form.Width / 8; $h = $form.Height / 2
    for ($i = 0; $i -lt 16; $i++) {
        $panel = New-Object Windows.Forms.Panel
        $panel.SetBounds([int](($i % 8) * $w), [int]([math]::Floor($i / 8) * $h), [int]$w, [int]$h)
        $panel.BackColor = [Drawing.ColorTranslator]::FromHtml('#' + $colors[$i])
        $form.Controls.Add($panel)
    }
    $mover = New-Object Windows.Forms.Panel
    $mover.BackColor = 'Magenta'; $mover.SetBounds(0, [int]($h - 10), 20, 20)
    $form.Controls.Add($mover); $mover.BringToFront()
    $timer = New-Object Windows.Forms.Timer
    $timer.Interval = 33
    $timer.Add_Tick({ $mover.Left = ($mover.Left + 7) % $form.Width })
    $timer.Start()
    [Windows.Forms.Application]::Run($form)
}

# The biggest difference, over the three color channels, inside each color.
function Get-WorstDifference([Drawing.Bitmap]$Bitmap, [int[]]$Patches, [int]$OffsetX = 0, [int]$OffsetY = 0) {
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $worst = 0
    foreach ($i in $Patches) {
        $x = [int]((($i % 8) + 0.5) * $screen.Width / 8) - $OffsetX
        $y = [int]($(if ($i -lt 8) { 0.4 } else { 0.7 }) * $screen.Height) - $OffsetY
        $expected = [Drawing.ColorTranslator]::FromHtml('#' + $colors[$i]); $actual = $Bitmap.GetPixel($x, $y)
        $difference = ([math]::Abs($expected.R - $actual.R), [math]::Abs($expected.G - $actual.G), [math]::Abs($expected.B - $actual.B) | Measure-Object -Maximum).Maximum
        if ($difference -gt 0) { Write-Host "  color $($colors[$i]) at $x,$y is $('{0:X2}{1:X2}{2:X2}' -f $actual.R, $actual.G, $actual.B)" }
        $worst = [math]::Max($worst, $difference)
    }
    $worst
}
function Save-Screen([string]$Name) {   # for looking at a failed run
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bitmap).CopyFromScreen(0, 0, 0, 0, $bitmap.Size)
    $bitmap.Save("$OutputDir\$Label-$Name.png"); $bitmap.Dispose()
}

Start-Process "shell:AppsFolder\$($package.PackageFamilyName)!App"
Wait-Log 'Windows owns Print Screen' 1 60
$job = Start-Job $pattern -ArgumentList (, $colors)
try {
    Start-Sleep 12
    $result = [ordered]@{ Label = $Label; Version = "$($package.Version)"; StartMB = Get-MemoryMB }

    for ($i = 1; $i -le $Captures; $i++) {
        [Input]::Press(0x10, 0x2C)   # Shift+PrtSc: full screen
        Wait-Log '\] Captured \d+x\d+' $i 30
        Start-Sleep -Milliseconds 700
    }
    Save-Screen 'after-captures'
    Start-Sleep 3
    $result.AfterCapturesMB = Get-MemoryMB
    $times = Select-String '^(\S+ \S+) \[INFO\] (Capture requested|Captured)' $log | ForEach-Object { [datetime]$_.Matches[0].Groups[1].Value }
    $spans = for ($i = 0; $i + 1 -lt $times.Count; $i += 2) { ($times[$i + 1] - $times[$i]).TotalMilliseconds }
    $result.CaptureMs = [math]::Round((@($spans | Sort-Object)[[int]($spans.Count / 2)]))

    $png = Get-ChildItem "$state\Recent\*.png" | Sort-Object Name | Select-Object -Last 1
    Copy-Item $png.FullName "$OutputDir\$Label-capture.png"
    $bitmap = New-Object Drawing.Bitmap $png.FullName
    $result.CaptureSize = "$($bitmap.Width)x$($bitmap.Height)"
    $result.CaptureColorDifference = Get-WorstDifference $bitmap (0..15)
    $bitmap.Dispose()

    # Record an area: Ctrl+PrtSc, drag, double-click inside; Ctrl+PrtSc again stops. (Capta ignores an Enter sent by software.)
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $left = [int]($screen.Width / 8) + 10; $top = [int]($screen.Height * 0.25)   # below the overlay's toolbar
    [Input]::Press(0x11, 0x2C)
    Wait-Log 'showing overlay' 1 20
    Start-Sleep 2
    [Input]::Drag($left, $top, [int]($screen.Width * 7 / 8) - 10, [int]($screen.Height * 0.6))
    Start-Sleep 1
    Save-Screen 'overlay'
    [Input]::DoubleClick([int]($screen.Width / 2), [int]($screen.Height * 0.45))
    Wait-Log '\] Recording \d+x\d+ to' 1 20
    Start-Sleep $RecordSeconds
    Save-Screen 'recording'
    $result.RecordingMB = Get-MemoryMB
    [Input]::Press(0x11, 0x2C)
    Wait-Log '\] Recorded \d+x\d+' 1 30
    $line = (Select-String '\] Recorded (\d+x\d+), (\S+) to (.+)$' $log | Select-Object -Last 1).Matches[0].Groups
    $result.VideoSize = $line[1].Value
    $result.VideoLength = $line[2].Value
    Copy-Item $line[3].Value "$OutputDir\$Label-recording.mp4"
    $result.VideoFrames = [int](ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $line[3].Value)
    ffmpeg -v error -y -ss 2 -i $line[3].Value -frames:v 1 "$OutputDir\$Label-frame.png"
    if ($LASTEXITCODE -ne 0) { throw 'The recording does not play.' }
    $bitmap = New-Object Drawing.Bitmap "$OutputDir\$Label-frame.png"
    $result.VideoColorDifference = Get-WorstDifference $bitmap (2..5) $left $top   # row 1, inside the recorded area
    $bitmap.Dispose()

    Start-Sleep 12
    $result.EndMB = Get-MemoryMB
    $result.Errors = @(Select-String '\[ERROR\]' $log).Count
    Select-String '\[ERROR\]' $log | ForEach-Object { Write-Host $_.Line }
    [pscustomobject]$result | ConvertTo-Json | Set-Content "$OutputDir\$Label.json" -Encoding utf8
    [pscustomobject]$result | Format-List | Out-String | Write-Host
}
finally {
    Stop-Job $job; Remove-Job $job -Force
    Copy-Item $log "$OutputDir\$Label-capta.log" -ErrorAction SilentlyContinue
}
