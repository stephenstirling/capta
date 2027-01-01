using System.Diagnostics;
using Xunit;

namespace Capta.Tests;

/// <summary>
/// Runs installer/Install-Capta.ps1 itself in Windows PowerShell, with Windows' package and process commands replaced
/// by stand-ins, so nothing is installed or closed and the PC's own Capta isn't involved.
/// </summary>
public sealed class InstallScriptTests : IDisposable
{
    private const string Family = "StephenStirling.Capta_test";
    private readonly string _folder = Directory.CreateTempSubdirectory("capta-setup-test").FullName;

    private string Running => Path.Combine(_folder, "running");
    private string Calls => Path.Combine(_folder, "calls.txt");
    private string LogPath => Path.Combine(_folder, "Packages", Family, "LocalState", "capta.log");

    public InstallScriptTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        // An old refusal is already in the log; only what follows the new request counts.
        File.WriteAllText(LogPath, "2026-01-01 [INFO] Ignoring --quit: a recording is in progress\r\n");
        File.WriteAllText(Calls, "");
        File.WriteAllText(Running, "");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <param name="onQuit">C# run when the script asks Capta to quit.</param>
    private int Run(string step, string onQuit, bool developmentMode = false)
    {
        var harness = Path.Combine(_folder, "harness.ps1");
        File.WriteAllText(harness, $$"""
            $dir = '{{_folder}}'
            Add-Type -TypeDefinition @'
            using System.IO;
            namespace CaptaSetup { public static class Activator {
                const string Dir = @"{{_folder}}";
                public static void Start(string id, string arguments) {
                    File.AppendAllText(Path.Combine(Dir, "calls.txt"), "start " + id + " " + arguments + "\n");
                    if (arguments == "--quit") { {{onQuit}} }
                }
            } }
            '@
            function Get-AppxPackage { [pscustomobject]@{ InstallLocation = 'C:\Apps\Capta'; PackageFamilyName = '{{Family}}'; PackageFullName = 'Capta'; IsDevelopmentMode = ${{developmentMode}} } }
            function Get-Process {
                param($Name, $Id)
                if ($Id) { return [pscustomobject]@{ SessionId = 1 } }
                [pscustomobject]@{ SessionId = 1; Path = 'C:\Apps\CaptaPreview\Capta.exe' }   # another Capta: never counts
                if (Test-Path "$dir\running") { [pscustomobject]@{ SessionId = 1; Path = 'C:\Apps\Capta\Capta.exe' } }
            }
            function Add-AppxPackage { param($Path, [switch]$ForceUpdateFromAnyVersion) Add-Content "$dir\calls.txt" "add $ForceUpdateFromAnyVersion" }
            function Remove-AppxPackage { param([Parameter(ValueFromPipeline)]$Package, [switch]$PreserveApplicationData) process { Add-Content "$dir\calls.txt" "remove keep=$PreserveApplicationData" } }
            & '{{RepoFiles.PathTo("installer/Install-Capta.ps1")}}' -Step {{step}} -Folder $dir -QuitSeconds 2
            exit $LASTEXITCODE
            """);
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", harness })
            start.ArgumentList.Add(argument);
        start.Environment["LOCALAPPDATA"] = _folder;
        start.Environment["TEMP"] = _folder;
        start.Environment["TMP"] = _folder;
        start.Environment["CI"] = "true"; // don't start Capta after installing
        start.Environment.Remove("PSModulePath"); // PowerShell 7's modules, when the tests run from it
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal("", errors);
        return process.ExitCode;
    }

    private static string Refuse(string reason) =>
        $"File.AppendAllText(Path.Combine(Dir, @\"Packages\\{Family}\\LocalState\\capta.log\"), \"{reason}\\r\\n\");";

    [Fact]
    public void Close_waits_for_Capta_to_quit()
    {
        Assert.Equal(0, Run("Close", "File.Delete(Path.Combine(Dir, \"running\"));"));
        Assert.Contains($"start {Family}!App --quit", File.ReadAllText(Calls));
    }

    [Fact]
    public void Close_does_nothing_when_Capta_is_not_running()
    {
        File.Delete(Running);
        Assert.Equal(0, Run("Close", ""));
        Assert.Equal("", File.ReadAllText(Calls));
    }

    [Theory]
    [InlineData(Capta.Services.LaunchSwitches.RefusedRecording, 4)]
    [InlineData(Capta.Services.LaunchSwitches.RefusedMarkup, 5)]
    [InlineData("something else", 6)]
    public void Close_says_why_Capta_stays_open(string reason, int code)
    {
        Assert.Equal(code, Run("Close", Refuse(reason)));
        Assert.True(File.Exists(Running));
    }

    [Fact]
    public void Install_stops_when_Capta_was_opened_again()
    {
        Assert.Equal(6, Run("Install", ""));
        Assert.Equal("", File.ReadAllText(Calls));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Install_never_removes_Capta_with_its_settings(bool developmentMode)
    {
        File.Delete(Running);
        Assert.Equal(0, Run("Install", "", developmentMode));
        var calls = File.ReadAllText(Calls);
        Assert.Contains("add True", calls);
        Assert.Equal(developmentMode, calls.Contains("remove keep=True"));
        Assert.DoesNotContain("remove keep=False", calls);
    }
}
