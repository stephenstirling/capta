using System.Diagnostics;
using Integra.Models;
using Integra.Services;
using Microsoft.Win32;
using Xunit;
using Xunit.Abstractions;

namespace Integra.Tests;

/// <summary>
/// Capta's own test of Integra (tools/Test-Integra.ps1 copies it into a checkout of Integra): what Integra's code does when
/// Capta 1.2.0 is released, on a runner with the real, running 1.1.5. CAPTA_RELEASES holds 1.2.0 and 1.2.1, built and
/// signed as a release. INTEGRA_060 is set for the 0.6.0 branch, whose InstallAsync also takes the copy that is present.
/// It follows SuiteManager.InstallOrUpdateAsync, which needs Integra's window and so can't run here.
/// </summary>
public class CaptaInIntegraTests(ITestOutputHelper output)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Capta");
    private static readonly string Releases = Environment.GetEnvironmentVariable("CAPTA_RELEASES")!;

    private void Say(string text) => output.WriteLine("FOUND: " + text);

    [Fact]
    public async Task Capta_1_2_0_appears()
    {
        AppCommand.IsAdministrator = () => false; // the runner is one; people aren't
#if INTEGRA_060
        RunningApps.List = RunningApps.ListPrograms; // Integra's tests see only programs in the temporary folder; Integra itself sees all
#endif
        var catalog = System.Text.Json.JsonSerializer.Deserialize<List<CatalogEntry>>(File.ReadAllText(Environment.GetEnvironmentVariable("INTEGRA_CATALOG")!), JsonFile.Options)!;
        var entry = catalog.Single(e => e.Id == "capta");
        var github = new FakeGitHub();
        var v120 = github.Add("v1.2.0", Path.Combine(Releases, "1.2.0"));
        var v121 = github.Add("v1.2.1", Path.Combine(Releases, "1.2.1"));
        github.Install();
        var store = new InstallStore();
        var service = new InstallerService();

        // The record as Integra writes it after running Capta's setup: the package's folder, and no stop command.
        var found = (await InstalledAppDetector.DetectAsync(new[] { entry }, default))["capta"];
        Say($"an untracked Capta is detected as {found.Kind} {found.Version}");
        var record = new InstallRecord
        {
            Id = "capta", Kind = InstallKind.Installer, Version = "1.1.5", Path = found.Path, ExeName = found.ExeName,
            StopCommand = entry.StopCommand.Length > 0 ? entry.StopCommand : null, AssetName = "Capta-Setup-1.1.5-x64.exe", InstalledAt = DateTimeOffset.UtcNow,
        };
        store.Set(record);
        Assert.Single(Process.GetProcessesByName("Capta"));

        Say("with Capta running, an automatic update to 1.2.0 " + (Automatic(entry, record) ? "goes ahead" : "waits until Capta is closed"));
        var old = Process.GetProcessesByName("Capta").Single();
        record = await Update(service, store, entry, v120, record);
        Say($"1.2.0 is recorded as {record.Kind}, {Path.GetRelativePath(AppPaths.Root, record.Path!)}");

        // Capta's own part: the old one goes, whoever started the new one.
        await WaitFor(() => File.Exists(Path.Combine(Data, "move.json")) && File.ReadAllText(Path.Combine(Data, "move.json")).Contains("\"OldRemoved\": true"), "the move finishes");
        Assert.True(old.HasExited);
        Assert.Equal(record.Path, Running(), ignoreCase: true);
        Assert.Equal($"\"{record.Path}\" --startup", Startup());
        Assert.Contains("\"AutoCopy\": false", File.ReadAllText(Path.Combine(Data, "settings.json")));
        var detected = await InstalledAppDetector.DetectAsync(new[] { entry }, default);
        Say("afterwards Windows lists " + (detected.Count == 0 ? "no second Capta" : $"another Capta: {detected["capta"].Kind} {detected["capta"].Version}"));
        Assert.Empty(detected);
        StartMenuShortcuts.Sync(new[] { ("Capta", (InstallRecord?)record) });
        Assert.True(File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Capta.lnk")));

        // From one 1.2 version to the next.
        var settings = File.ReadAllText(Path.Combine(Data, "settings.json"));
        Say("with 1.2.0 running, an automatic update to 1.2.1 " + (Automatic(entry, record) ? "goes ahead" : "waits until Capta is closed"));
        var first = record;
        record = await Update(service, store, entry, v121, record);
        await Task.Delay(3000);
        Say("after the update to 1.2.1, Capta " + (Running() is { } now ? "runs again from " + Path.GetRelativePath(AppPaths.Root, now) : "is closed until it is opened or Windows starts it"));
        Assert.Equal($"\"{record.Path}\" --startup", Startup());
        if (Running() is null) InstallerService.Open(entry, record, "--startup");
        await WaitFor(() => Running() is not null && Started(record), "1.2.1 runs");
        Assert.Equal(record.Path, Running(), ignoreCase: true);
        Assert.Equal(settings, File.ReadAllText(Path.Combine(Data, "settings.json")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(Data, "Recent"), "*.png").Length);
        Assert.True(Directory.Exists(Path.Combine(Data, "from-1.1")));
        Assert.True(File.Exists(first.Path), "the version before it is kept, to go back to");
        Say($"Integra can go back to: {string.Join(", ", record.History.Select(h => h.Version))}");

        // Integra's own "go back" between 1.2 versions, then removing Capta.
        record = await service.RestorePortableAsync(entry, record, record.History.First(h => h.Version == "1.2.0"), _ => { }, default);
        await AppRegistration.SaveAndRegisterAsync(store, record, _ => { });
        Assert.Equal($"\"{first.Path}\" --startup", Startup());
        InstallerService.Open(entry, record, "--startup");
        await WaitFor(() => Running() is not null && Started(record), "1.2.0 runs again");
        Assert.Equal(settings, File.ReadAllText(Path.Combine(Data, "settings.json")));

        await service.UninstallAsync(entry, record, _ => { }, default);
        store.Remove("capta");
        Assert.Null(Running());
        Assert.False(Directory.Exists(Path.Combine(AppPaths.Apps, "capta")));
        Say("after Uninstall, the startup entry is " + (Startup() is null ? "gone" : "still there, pointing at a file that is gone"));
        Say("after Uninstall, settings and captures are " + (File.Exists(Path.Combine(Data, "settings.json")) ? "kept" : "gone"));
    }

    /// <summary>SuiteManager.InstallOrUpdateAsync for a person who pressed Update (and agreed to have Capta closed).</summary>
    private async Task<InstallRecord> Update(InstallerService service, InstallStore store, CatalogEntry entry, ReleaseInfo release, InstallRecord previous)
    {
        void Stage(string s) => output.WriteLine($"  Integra: {s}");
        var running = Running();
#if INTEGRA_060
        var background = AutoUpdateGate.ClosesAndReturns(entry, previous);
        if (running is not null && !background) await InstallerService.EnsureClosedAsync(entry, previous, mayClose: true, Stage, default);
        var record = await service.InstallAsync(entry, release, previous, new Progress<double>(), Stage, default, false, previous, mayClose: true);
#else
        var record = await service.InstallAsync(entry, release, previous, new Progress<double>(), Stage, default, false);
#endif
        Say($"once {release.Version} is unpacked, the running Capta " + (running is null ? "was not there" : Running() is null ? "was closed" : "is still open"));
        record.History = InstallerService.HistoryAfterInstall(previous, record);
        var code = await AppRegistration.SaveAndRegisterAsync(store, record, Stage);
        Assert.Equal(0, code);
#if INTEGRA_060
        if (running is not null && !RunningApps.IsRunning(entry, record)) InstallerService.Open(entry, record, entry.BackgroundLaunchArgs);
#endif
        return record;
    }

    private static bool Automatic(CatalogEntry entry, InstallRecord record) =>
#if INTEGRA_060
        AutoUpdateGate.ClosesAndReturns(entry, record);
#else
        !AutoUpdateGate.MustWaitForExit(record.ExeName, AppStopper.IsRunning,
            entry.RunsInBackground && (record.StopCommand is { Length: > 0 } || entry.StopCommand.Length > 0) && record.Path is { Length: > 0 });
#endif

    private static string? Running() => Process.GetProcessesByName("Capta").FirstOrDefault()?.MainModule?.FileName;

    /// <summary>The newest start in Capta's log got as far as its tray icon.</summary>
    private static bool Started(InstallRecord record)
    {
        using var reader = new StreamReader(new FileStream(Path.Combine(Data, "capta.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var log = reader.ReadToEnd();
        return log.LastIndexOf("Tray icon", StringComparison.Ordinal) > log.LastIndexOf("Starting (pid", StringComparison.Ordinal);
    }

    private static string? Startup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("Capta") as string;
    }

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        for (var i = 0; i < 300; i++)
        {
            try { if (condition()) return; } catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await Task.Delay(200);
        }
        Assert.Fail("Not within a minute: " + what);
    }
}
