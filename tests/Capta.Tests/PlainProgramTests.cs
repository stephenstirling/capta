using System.Text.RegularExpressions;
using Capta.Services;

namespace Capta.Tests;

/// <summary>Settings, startup and folders of the plain program (docs/plan-1.2.0.md).</summary>
public sealed class PlainProgramTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("capta-plain").FullName;
    private string SettingsFile => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(3)]
    [InlineData(240.0)]
    [InlineData(203.5)]
    [InlineData(1e300)]
    [InlineData("Ctrl+\"Å\" \u2192")]
    public void A_setting_comes_back_as_the_same_value_and_type(object value)
    {
        new JsonSettingsStore(SettingsFile).Set("Key", value);
        Assert.Equal(value, new JsonSettingsStore(SettingsFile).Get("Key"));
    }

    [Fact]
    public void Removing_a_setting_restores_its_default()
    {
        var store = new JsonSettingsStore(SettingsFile);
        store.Set("Key", 1);
        store.Set("Key", null);
        Assert.Null(new JsonSettingsStore(SettingsFile).Get("Key"));
    }

    [Theory]
    [InlineData("{ \"AutoCopy\": tr")]
    [InlineData("[]")]
    [InlineData("")]
    public void A_damaged_settings_file_is_kept_aside(string content)
    {
        File.WriteAllText(SettingsFile, content);
        var store = new JsonSettingsStore(SettingsFile);
        Assert.Null(store.Get("AutoCopy"));
        store.Set("AutoCopy", true);
        Assert.Equal(content, File.ReadAllText(Path.Combine(_folder, "settings.damaged.json")));
    }

    [Fact]
    public void The_startup_entry_follows_the_switch()
    {
        var registry = new FakeRegistry();
        var entry = new StartupEntry(registry, @"C:\Apps\Capta\Capta.exe", isInstalledCopy: true);
        Assert.Equal(StartupChoice.Off, entry.Choice);
        Assert.Equal(StartupChoice.On, entry.Set(true));
        Assert.Equal("\"C:\\Apps\\Capta\\Capta.exe\" --startup", registry.Command);
        Assert.Equal(StartupChoice.Off, entry.Set(false));
    }

    [Fact]
    public void Turned_off_in_Windows_stays_off()
    {
        var registry = new FakeRegistry { Command = "x", Approved = [3, 0, 0] };
        var entry = new StartupEntry(registry, @"C:\Apps\Capta\Capta.exe", isInstalledCopy: true);
        Assert.Equal(StartupChoice.OffInWindows, entry.Set(true));
        registry.Approved = [2, 0, 0];
        Assert.Equal(StartupChoice.On, entry.Choice);
    }

    [Fact]
    public void After_an_update_an_existing_entry_points_at_the_new_folder_and_none_is_added()
    {
        var registry = new FakeRegistry();
        var entry = new StartupEntry(registry, @"C:\New\Capta.exe", isInstalledCopy: true);
        entry.PointHere();
        Assert.Null(registry.Command);
        registry.Command = @"""C:\Old\Capta.exe"" --startup";
        entry.PointHere();
        Assert.Equal(@"""C:\New\Capta.exe"" --startup", registry.Command);
    }

    [Fact]
    public void A_build_never_changes_what_starts_with_Windows()
    {
        var registry = new FakeRegistry { Command = "theirs" };
        var entry = new StartupEntry(registry, @"C:\src\bin\Debug\Capta.exe", isInstalledCopy: false);
        entry.Set(true);
        entry.PointHere();
        entry.Set(false);
        Assert.Equal("theirs", registry.Command);
    }

    [Theory]
    [InlineData(@"C:\Tools\Capta\Capta.exe", null, true)]
    [InlineData(@"C:\src\capta\src\Capta\bin\x64\Release\Capta.exe", null, false)]
    [InlineData(@"C:\Temp\Capta\Capta.exe", null, false)]
    [InlineData(@"C:\Integra\Apps\capta\1.2.0\Capta.exe", @"C:\Integra\Apps\capta\1.2.1\Capta.exe", false)]
    [InlineData(@"C:\Integra\Apps\capta\1.2.1\Capta.exe", @"C:\Integra\Apps\capta\1.2.1\Capta.exe", true)]
    public void Only_the_installed_copy_takes_over(string exe, string? integra, bool installed) =>
        Assert.Equal(installed, StartupEntry.IsInstalledCopy(exe, integra, @"C:\Temp\"));

    [Theory]
    [InlineData("""[ { "Id": "capta", "Path": "C:\\Integra\\Apps\\capta\\1.2.0\\Capta.exe" } ]""", @"C:\Integra\Apps\capta\1.2.0\Capta.exe")]
    [InlineData("""[ { "Id": "capta", "Path": "C:\\Program Files\\WindowsApps\\StephenStirling.Capta_1.1.5.0_x64\\Capta.exe" } ]""", null)]
    [InlineData("""[ { "Id": "porta", "Path": "C:\\Integra\\Apps\\capta\\1.2.0\\Capta.exe" } ]""", null)]
    [InlineData("""[ { "Id": "capta" } ]""", null)]
    [InlineData("not json", null)]
    public void Integras_record_names_the_plain_program_only(string json, string? expected) =>
        Assert.Equal(expected, IntegraManagement.ProgramIn(json, @"C:\Integra\Apps\capta"));

    [Fact]
    public void The_switches_for_Integra_are_understood()
    {
        Assert.True(LaunchSwitches.Has("--register", LaunchSwitches.Register));
        Assert.True(LaunchSwitches.Has("Capta.exe --UNINSTALL-CLEANUP", LaunchSwitches.UninstallCleanup));
        Assert.False(LaunchSwitches.Has("--startup", LaunchSwitches.Register));
    }

    [Fact]
    public void Only_AppFolders_and_the_store_ask_the_package_for_its_data()
    {
        // ApplicationData.Current throws in the plain program, so nothing else may use it.
        var users = RepoFiles.AppSources(".cs").Where(s => s.Text.Contains("ApplicationData.Current")).Select(s => Path.GetFileName(s.Path)).Order();
        Assert.Equal(["AppFolders.cs", "SettingsStore.cs"], users);
    }

    [Fact]
    public void The_border_card_is_shown_once_and_opens_Windows_own_setting()
    {
        var app = RepoFiles.Read("src/Capta/App.xaml.cs");
        Assert.Contains("if (!BorderAccess.Refused || Settings.BorderExplained) return;\n        Settings.BorderExplained = true;", app);
        Assert.Equal(2, Regex.Count(app, @"^            ExplainBorderOnce\(\);", RegexOptions.Multiline)); // a screenshot and a recording
        Assert.Contains("\"ms-settings:privacy-graphicscapturewithoutborder\"", RepoFiles.Read("src/Capta/Capture/BorderAccess.cs"));
        Assert.Contains("Links.OpenAsync(BorderAccess.SettingsUri)", RepoFiles.Read("src/Capta/Views/BorderNoticeWindow.xaml.cs"));
        Assert.Contains("Content=\"Open Windows setting\"", RepoFiles.Read("src/Capta/Views/BorderNoticeWindow.xaml"));
    }

    private sealed class FakeRegistry : IStartupRegistry
    {
        public string? Command { get; set; }
        public byte[]? Approved { get; set; }
    }
}
