using Capta.Services;

namespace Capta.Tests;

/// <summary>Moving from the 1.1.x package to the plain program: everything kept, a backup, and no step that can lose data.</summary>
public sealed class DataMoveTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("capta-move").FullName;
    private readonly FakeOldCapta _old;
    private bool? _startup;

    public DataMoveTests() => _old = new FakeOldCapta(Path.Combine(_root, "old", "Recent"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string New => Path.Combine(_root, "new");
    private string At(params string[] parts) => Path.Combine([New, .. parts]);
    private DataMove Move => new(New, on => _startup = on);

    [Fact]
    public void Settings_shortcuts_and_recent_captures_are_all_kept()
    {
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _));

        var settings = new JsonSettingsStore(At("settings.json"));
        foreach (var (key, value) in _old.Settings) Assert.Equal(value, settings.Get(key));
        Assert.Equal("Ctrl+Shift+S", settings.Get("Shortcut.Region"));
        Assert.Equal(240.0, settings.Get("SdrWhiteNits")); // still a double, not a whole number
        foreach (var file in Directory.GetFiles(_old.RecentFolder).Where(f => !f.EndsWith(".tmp")))
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(At("Recent", Path.GetFileName(file))));
        Assert.False(_old.Removed); // only once the new Capta is up
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_startup_choice_is_kept(bool on)
    {
        _old.Startup = on;
        Move.Run(_old, Now, out _);
        Assert.Equal(on, _startup);
    }

    [Theory]
    [InlineData(CloseResult.Recording)]
    [InlineData(CloseResult.UnkeptMarkup)]
    [InlineData(CloseResult.StillRunning)]
    public void A_busy_old_Capta_stops_the_move_and_nothing_changes(CloseResult busy)
    {
        _old.CloseResult = busy;
        Assert.Equal(MoveOutcome.Refused, Move.Run(_old, Now, out var close));
        Assert.Equal(busy, close);
        Assert.False(Directory.Exists(New));
        Assert.Null(_startup);

        _old.CloseResult = CloseResult.Closed;
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _)); // the next start moves
    }

    [Fact]
    public void The_backup_is_there_before_the_old_Capta_is_removed()
    {
        Move.Run(_old, Now, out _);
        _old.OnRemove = () =>
        {
            Assert.Equal(_old.Settings.Count, JsonSettingsStore.Read(At("from-1.1", "settings.json")).Count);
            Assert.Equal(3, Directory.GetFiles(At("from-1.1", "Recent")).Length);
        };
        Assert.True(Move.RemoveOld(_old, Now));
        Assert.True(_old.Removed);
    }

    [Fact]
    public void What_the_old_Capta_did_after_the_move_is_backed_up_before_it_goes()
    {
        Move.Run(_old, Now, out _);
        _old.Settings["AutoCopy"] = true;
        File.WriteAllText(Path.Combine(_old.RecentFolder, "4.png"), "a later capture");
        Move.RemoveOld(_old, Now);
        Assert.Equal(true, JsonSettingsStore.Read(At("from-1.1", "settings.json"))["AutoCopy"]);
        Assert.True(File.Exists(At("from-1.1", "Recent", "4.png")));
        Assert.Equal(false, new JsonSettingsStore(At("settings.json")).Get("AutoCopy")); // the new Capta's own are not replaced
    }

    [Fact]
    public void A_busy_old_Capta_is_not_removed_and_the_next_start_tries_again()
    {
        Move.Run(_old, Now, out _);
        _old.CloseResult = CloseResult.Recording;
        Assert.False(Move.RemoveOld(_old, Now));
        Assert.False(_old.Removed);
        _old.CloseResult = CloseResult.Closed;
        Assert.True(Move.RemoveOld(_old, Now));
    }

    [Fact]
    public void A_removal_that_fails_is_tried_again()
    {
        Move.Run(_old, Now, out _);
        _old.OnRemove = () => throw new IOException("Windows said no");
        Assert.Throws<IOException>(() => Move.RemoveOld(_old, Now));
        _old.OnRemove = null;
        Assert.True(Move.RemoveOld(_old, Now));
    }

    [Fact]
    public async Task A_file_that_something_reads_for_a_moment_does_not_stop_the_move()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At("move.json"))!);
        File.WriteAllText(At("move.json"), "{ \"Stage\": \"Moving\" }");
        var reader = new FileStream(At("move.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Delay(400).ContinueWith(_ => reader.Dispose(), TaskScheduler.Default);
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _));
        await release;
    }

    [Fact]
    public void A_removal_cut_off_by_a_power_loss_never_damages_the_backup()
    {
        Move.Run(_old, Now, out _);
        _old.OnRemove = () =>
        {
            _old.Settings.Clear();
            File.Delete(Path.Combine(_old.RecentFolder, "1.png"));
            throw new PowerLossException();
        };
        Assert.Throws<PowerLossException>(() => Move.RemoveOld(_old, Now));
        _old.OnRemove = null;
        Assert.True(Move.RemoveOld(_old, Now));
        Assert.Equal(7, JsonSettingsStore.Read(At("from-1.1", "settings.json")).Count);
        Assert.True(File.Exists(At("from-1.1", "Recent", "1.png")));
    }

    [Fact]
    public void A_1_1_installed_again_later_is_left_alone()
    {
        Move.Run(_old, Now, out _);
        Move.RemoveOld(_old, Now);
        _old.Removed = false;
        Assert.Equal(MoveOutcome.Nothing, Move.Run(_old, Now, out _));
        Assert.False(Move.RemoveOld(_old, Now));
        Assert.False(_old.Removed);
    }

    [Fact]
    public void The_backup_stays_until_the_new_Capta_has_worked()
    {
        var later = Now + DataMove.KeepBackupFor;
        Move.Run(_old, Now, out _);
        Assert.False(Move.DeleteBackupIfWorked(later)); // the old one is still installed
        Move.RemoveOld(_old, Now);
        Assert.False(Move.DeleteBackupIfWorked(later)); // no capture yet
        Move.CaptureTaken();
        Assert.False(Move.DeleteBackupIfWorked(later - TimeSpan.FromMinutes(1))); // too soon
        Assert.True(Directory.Exists(At("from-1.1")));

        Assert.True(Move.DeleteBackupIfWorked(later));
        Assert.False(Directory.Exists(At("from-1.1")));
        Assert.True(File.Exists(At("settings.json")));
        Assert.Equal(3, Directory.GetFiles(At("Recent")).Length);
        Assert.False(Move.DeleteBackupIfWorked(later));
    }

    /// <summary>
    /// A stop at every point where the move asks something of the old Capta or sets the startup entry, then a new start.
    /// </summary>
    [Fact]
    public void A_move_stopped_anywhere_starts_again_and_loses_nothing()
    {
        for (var step = 1; ; step++)
        {
            var root = Path.Combine(New, step.ToString());
            _old.FailAt(step);
            var stopped = false;
            try { new DataMove(root, _ => _old.Step()).Run(_old, Now, out _); }
            catch (PowerLossException) { stopped = true; }
            _old.FailAt(0);
            if (!stopped)
            {
                Assert.True(step > 5, "The steps were not exercised.");
                return;
            }
            Assert.False(_old.Removed);
            Assert.Equal(MoveOutcome.Moved, new DataMove(root, _ => { }).Run(_old, Now, out _));
            Assert.Equal(_old.Settings.Count, JsonSettingsStore.Read(Path.Combine(root, "settings.json")).Count);
            Assert.Equal(3, Directory.GetFiles(Path.Combine(root, "Recent")).Length);
        }
    }

    [Fact]
    public void Stopped_after_the_backup_and_the_old_Capta_is_gone_the_backup_is_used()
    {
        Assert.Throws<PowerLossException>(() => new DataMove(New, _ => throw new PowerLossException()).Run(_old, Now, out _));
        Assert.Equal(MoveOutcome.Moved, Move.Run(null, Now, out _));
        Assert.Equal("Ctrl+Shift+S", new JsonSettingsStore(At("settings.json")).Get("Shortcut.Region"));
        Assert.Equal(3, Directory.GetFiles(At("Recent")).Length);
    }

    [Fact]
    public void Without_an_old_Capta_it_is_a_first_run_and_a_later_1_1_never_replaces_it()
    {
        Assert.Equal(MoveOutcome.Nothing, Move.Run(null, Now, out _));
        new JsonSettingsStore(At("settings.json")).Set("AutoCopy", true);
        Assert.Equal(MoveOutcome.Nothing, Move.Run(_old, Now, out _));
        Assert.False(Move.RemoveOld(_old, Now));
        Assert.Equal(true, new JsonSettingsStore(At("settings.json")).Get("AutoCopy"));
    }

    [Fact]
    public void Damaged_or_missing_history_is_moved_as_it_is()
    {
        File.WriteAllText(Path.Combine(_old.RecentFolder, "index.json"), "{ cut off");
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _));
        Assert.Equal("{ cut off", File.ReadAllText(At("Recent", "index.json")));

        Directory.Delete(_old.RecentFolder, recursive: true);
        Assert.Equal(MoveOutcome.Moved, new DataMove(Path.Combine(New, "empty"), _ => { }).Run(_old, Now, out _));
    }

    [Fact]
    public void A_capture_that_cant_be_read_stops_the_move()
    {
        using (File.Open(Path.Combine(_old.RecentFolder, "1.png"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Move.Run(_old, Now, out _));
        Assert.False(File.Exists(At("settings.json")));
        Assert.False(Move.RemoveOld(_old, Now)); // never without a finished move
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _));
    }

    [Fact]
    public void A_damaged_move_file_removes_and_replaces_nothing()
    {
        Move.Run(_old, Now, out _);
        File.WriteAllText(At("move.json"), "{ cut off");
        Assert.Equal(MoveOutcome.Nothing, Move.Run(_old, Now, out _));
        Assert.False(Move.RemoveOld(_old, Now));
    }

    [Fact]
    public void Going_back_gives_the_old_Capta_its_data_and_keeps_the_new_ones()
    {
        var settings = new Dictionary<string, object>(_old.Settings);
        _old.Startup = false;
        Move.Run(_old, Now, out _);
        Move.RemoveOld(_old, Now);
        // Used since: another setting, another capture. Then a fresh 1.1.5 is installed.
        new JsonSettingsStore(At("settings.json")).Set("AutoCopy", true);
        File.WriteAllText(At("Recent", "4.png"), "since the update");
        _old.Reinstall();
        _startup = null;

        Assert.True(Move.CanGoBack);
        Assert.Equal(CloseResult.Closed, Move.GoBack(_old, Now));
        Assert.Equal(settings, _old.Settings);
        Assert.Equal(["1.png", "2.png", "index.json"], Directory.GetFiles(_old.RecentFolder).Select(Path.GetFileName).Order());
        Assert.False(_old.Startup);
        Assert.False(_startup); // the new Capta no longer starts with Windows
        var kept = Assert.Single(Directory.GetDirectories(New, "before-going-back-*"));
        Assert.True(File.Exists(Path.Combine(kept, "Recent", "4.png")));
        Assert.Equal(true, JsonSettingsStore.Read(Path.Combine(kept, "settings.json"))["AutoCopy"]);
        Assert.False(Move.CanGoBack);
    }

    [Fact]
    public void After_going_back_only_the_user_starts_another_move()
    {
        Move.Run(_old, Now, out _);
        Move.RemoveOld(_old, Now);
        _old.Reinstall();
        Move.GoBack(_old, Now);
        Assert.True(Move.WentBack);
        Assert.False(Move.IsDue(oldInstalled: true)); // Integra updating the new Capta must not undo it
        Assert.False(Move.RemoveOld(_old, Now));
        _old.Settings["AutoCopy"] = true;
        Assert.Equal(MoveOutcome.Moved, Move.Run(_old, Now, out _)); // opened by the user
        Assert.Equal(true, new JsonSettingsStore(At("settings.json")).Get("AutoCopy"));
    }

    [Fact]
    public void A_busy_old_Capta_stops_going_back_and_nothing_changes()
    {
        Move.Run(_old, Now, out _);
        Move.RemoveOld(_old, Now);
        _old.Reinstall();
        _old.CloseResult = CloseResult.Recording;
        Assert.Equal(CloseResult.Recording, Move.GoBack(_old, Now));
        Assert.Empty(_old.Settings);
        Assert.True(Move.CanGoBack);
        Assert.Empty(Directory.GetDirectories(New, "before-going-back-*"));
    }

    [Fact]
    public void A_move_is_due_only_while_an_old_Capta_waits_for_it()
    {
        Assert.False(Move.IsDue(oldInstalled: false));
        Assert.True(Move.IsDue(oldInstalled: true));
        Move.Run(_old, Now, out _);
        Assert.True(Move.IsDue(oldInstalled: true)); // moved, not removed yet
        Move.RemoveOld(_old, Now);
        Assert.False(Move.IsDue(oldInstalled: true)); // installed again later by the user
        Assert.False(Move.CanGoBack && Move.WentBack);
    }

    private sealed class PowerLossException : Exception;

    private sealed class FakeOldCapta : IOldCapta
    {
        private int _failAt, _step;

        public FakeOldCapta(string recent)
        {
            RecentFolder = recent;
            Directory.CreateDirectory(recent);
            File.WriteAllText(Path.Combine(recent, "index.json"), "[]");
            File.WriteAllBytes(Path.Combine(recent, "1.png"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(recent, "2.png"), new byte[100_000]);
            File.WriteAllText(Path.Combine(recent, "3.png.tmp"), "half written");
        }

        public Dictionary<string, object> Settings { get; } = new()
        {
            ["AutoCopy"] = false, ["SdrWhiteNits"] = 240.0, ["RollOff"] = 2, ["HdrHandling"] = 1,
            ["Shortcut.Region"] = "Ctrl+Shift+S", ["CaptureFolder"] = @"D:\Captures \u00e9", ["StartupTask.FirstRunHandled"] = true,
        };

        public bool Startup { get; set; } = true;
        public CloseResult CloseResult { get; set; }
        public Action? OnRemove { get; set; }
        public bool Removed { get; set; }

        public void FailAt(int step) => (_failAt, _step) = (step, 0);
        public void Step() { if (++_step == _failAt) throw new PowerLossException(); }

        public string Version { get { Step(); return "1.1.5"; } }
        public string RecentFolder { get { Step(); return field; } }
        public IReadOnlyDictionary<string, object> ReadSettings() { Step(); return new Dictionary<string, object>(Settings); }
        public bool StartsWithWindows() { Step(); return Startup; }
        public CloseResult Close() { Step(); return CloseResult; }
        public void Remove() { OnRemove?.Invoke(); Removed = true; }

        public void Restore(IReadOnlyDictionary<string, object> settings, string recentFolder, bool startWithWindows)
        {
            Settings.Clear();
            foreach (var (key, value) in settings) Settings[key] = value;
            foreach (var file in Directory.GetFiles(recentFolder)) File.Copy(file, Path.Combine(RecentFolder, Path.GetFileName(file)));
            Startup = startWithWindows;
        }

        /// <summary>As setup leaves it: no settings, no captures, starting with Windows.</summary>
        public void Reinstall()
        {
            Settings.Clear();
            foreach (var file in Directory.GetFiles(RecentFolder)) File.Delete(file);
            (Startup, Removed) = (true, false);
        }
    }
}
