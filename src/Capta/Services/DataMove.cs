using System.Text.Json;
using System.Text.Json.Serialization;

namespace Capta.Services;

public enum CloseResult { Closed, Recording, UnkeptMarkup, StillRunning }

/// <summary>The Capta 1.1.x package on this PC, as far as the move needs it.</summary>
public interface IOldCapta
{
    string Version { get; }
    string RecentFolder { get; }
    IReadOnlyDictionary<string, object> ReadSettings();

    /// <summary>Whether it starts with Windows. Off in Windows' own settings counts as off.</summary>
    bool StartsWithWindows();

    /// <summary>Asks it to quit, and waits. Never force-closes it.</summary>
    CloseResult Close();

    /// <summary>Removes the package for this user, with its data. Needs no administrator.</summary>
    void Remove();

    /// <summary>Going back: replaces its settings, Recent captures and startup choice by these.</summary>
    void Restore(IReadOnlyDictionary<string, object> settings, string recentFolder, bool startWithWindows);
}

public enum MoveOutcome
{
    /// <summary>Nothing to do: already moved, or there was no old Capta.</summary>
    Nothing,
    Moved,
    /// <summary>The old Capta is busy; nothing was changed.</summary>
    Refused,
}

/// <summary>
/// Moves settings, shortcuts, Recent captures and the startup choice from the Capta 1.1.x package to the plain
/// program's folder (docs/plan-1.2.0.md). In order:
/// 1. the old Capta is asked to quit;
/// 2. its data is copied to from-1.1, and compared with the original;
/// 3. the new Capta's own copy is made from that, and compared; only then does move.json say "Moved";
/// 4. once the new Capta is up (<see cref="RemoveOld"/>), the old package is removed;
/// 5. from-1.1 stays until the new Capta has worked (<see cref="DeleteBackupIfWorked"/>).
/// Stopping anywhere (a crash, a power loss, a full disk) leaves the old Capta and its data as they were, and the
/// next start begins again.
/// </summary>
public sealed class DataMove(string folder, Action<bool> setStartWithWindows)
{
    /// <summary>How long the backup stays at least. It also takes a capture with the new Capta, and a later start.</summary>
    public static readonly TimeSpan KeepBackupFor = TimeSpan.FromDays(14);

    public const string BackupName = "from-1.1";
    private const string RecentName = "Recent";
    private const string SettingsName = "settings.json";

    public enum Stage
    {
        Moving, Moved, Fresh,
        /// <summary>The user went back to 1.1. Only opening this Capta again moves again.</summary>
        WentBack,
    }

    public sealed record State
    {
        public Stage Stage { get; init; }
        public string? FromVersion { get; init; }
        public DateTimeOffset MovedAt { get; init; }
        /// <summary>Windows was asked to remove the old package, so what is left of its data may be incomplete.</summary>
        public bool Removing { get; init; }
        public bool OldRemoved { get; init; }
        public bool TookCapture { get; init; }
        public bool BackupDeleted { get; init; }
    }

    /// <summary>Written last into the backup, so its presence means the backup is complete.</summary>
    public sealed record BackupInfo
    {
        public string Version { get; init; } = "";
        public bool StartWithWindows { get; init; }
        public DateTimeOffset TakenAt { get; init; }
    }

    private string StatePath => Path.Combine(folder, "move.json");
    private string Backup => Path.Combine(folder, BackupName);
    private static string InfoPath(string backup) => Path.Combine(backup, "backup.json");

    /// <summary>Steps 1 to 3. Run before anything reads settings. Throws when a copy fails; the old Capta is then untouched.</summary>
    public MoveOutcome Run(IOldCapta? old, DateTimeOffset now, out CloseResult close)
    {
        close = CloseResult.Closed;
        var state = ReadState();
        if (state is { Stage: Stage.Moved or Stage.Fresh }) return MoveOutcome.Nothing;
        if (old is null && !(state is not null && ReadInfo(Backup) is not null))
        {
            // A first run without an old Capta. Noted, so a 1.1.x installed later never replaces what is here now.
            WriteState(new State { Stage = Stage.Fresh });
            return MoveOutcome.Nothing;
        }

        if (old is not null)
        {
            close = old.Close();
            if (close != CloseResult.Closed) return MoveOutcome.Refused;
            WriteState(new State { Stage = Stage.Moving, FromVersion = old.Version });
            TakeBackup(old, now);
        }
        // else: interrupted after the backup was complete, and the old Capta has gone since. The backup has everything.

        var info = ReadInfo(Backup) ?? throw new IOException("The backup is not complete.");
        Apply(info);
        WriteState(new State { Stage = Stage.Moved, FromVersion = info.Version, MovedAt = now, OldRemoved = old is null });
        return MoveOutcome.Moved;
    }

    /// <summary>
    /// Step 4: once, after the new Capta has started. If the old one was used again since the move, its data is backed up
    /// again first. Once it is removed, a 1.1.x that the user installs again is left alone.
    /// </summary>
    public bool RemoveOld(IOldCapta? old, DateTimeOffset now)
    {
        if (ReadState() is not { Stage: Stage.Moved, OldRemoved: false } state) return false;
        if (old is not null)
        {
            if (old.Close() != CloseResult.Closed) return false; // next start
            // Not after a removal that was cut off (a power loss): half-deleted data must never replace the good backup.
            if (!state.Removing && !BackupMatches(old)) TakeBackup(old, now);
            WriteState(state = state with { Removing = true });
            try
            {
                old.Remove();
            }
            catch
            {
                if (BackupMatches(old)) WriteState(state with { Removing = false }); // refused, and nothing is gone
                throw;
            }
        }
        WriteState(state with { Removing = false, OldRemoved = true });
        return true;
    }

    /// <summary>A capture was taken: part of what shows that the new Capta works.</summary>
    public void CaptureTaken()
    {
        if (ReadState() is { Stage: Stage.Moved, TookCapture: false } state) WriteState(state with { TookCapture = true });
    }

    /// <summary>
    /// Step 5, at a later start: the old package is gone, the new Capta has taken a capture, and two weeks have passed.
    /// </summary>
    public bool DeleteBackupIfWorked(DateTimeOffset now)
    {
        if (ReadState() is not { Stage: Stage.Moved, OldRemoved: true, TookCapture: true, BackupDeleted: false } state
            || now - state.MovedAt < KeepBackupFor) return false;
        if (Directory.Exists(Backup)) Directory.Delete(Backup, recursive: true);
        WriteState(state with { BackupDeleted = true });
        return true;
    }

    /// <summary>Whether there is an old Capta that should be moved or removed without waiting for the user to open Capta.</summary>
    public bool IsDue(bool oldInstalled) =>
        oldInstalled && ReadState() is null or { Stage: Stage.Moving } or { Stage: Stage.Moved, OldRemoved: false };

    public bool WentBack => ReadState() is { Stage: Stage.WentBack };

    public bool CanGoBack => ReadState() is { Stage: Stage.Moved, BackupDeleted: false } && ReadInfo(Backup) is not null;

    /// <summary>
    /// Gives an installed 1.1.x its data back from the backup, which stays. This Capta's own settings and captures are
    /// kept in a folder of their own, because moving again replaces them. Not Closed: nothing was changed.
    /// </summary>
    public CloseResult GoBack(IOldCapta old, DateTimeOffset now)
    {
        if (!CanGoBack) throw new InvalidOperationException("There is no backup to go back to.");
        var close = old.Close();
        if (close != CloseResult.Closed) return close;

        var kept = Path.Combine(folder, $"before-going-back-{now:yyyyMMdd-HHmmss}");
        CopyFolder(Path.Combine(folder, RecentName), Path.Combine(kept, RecentName));
        if (File.Exists(Path.Combine(folder, SettingsName))) CopyFile(Path.Combine(folder, SettingsName), Path.Combine(kept, SettingsName));

        var info = ReadInfo(Backup)!;
        var settings = JsonSettingsStore.Read(Path.Combine(Backup, SettingsName));
        var recent = Path.Combine(Backup, RecentName);
        old.Restore(settings, recent, info.StartWithWindows);
        if (!SameSettings(settings, Supported(old.ReadSettings())) || !SameFiles(recent, old.RecentFolder))
            throw new IOException("What the old Capta has now does not match the backup.");
        setStartWithWindows(false);
        WriteState(ReadState()! with { Stage = Stage.WentBack });
        return CloseResult.Closed;
    }

    private void TakeBackup(IOldCapta old, DateTimeOffset now)
    {
        var temp = Backup + ".tmp";
        DeleteFolder(temp);
        Directory.CreateDirectory(temp);
        var settings = Supported(old.ReadSettings());
        JsonSettingsStore.Write(Path.Combine(temp, SettingsName), settings);
        CopyFolder(old.RecentFolder, Path.Combine(temp, RecentName));
        // Read again from the old Capta, not from memory: this is what makes it safe to remove it later.
        if (!SameSettings(JsonSettingsStore.Read(Path.Combine(temp, SettingsName)), Supported(old.ReadSettings()))
            || !SameFiles(old.RecentFolder, Path.Combine(temp, RecentName)))
            throw new IOException("The backup does not match the old Capta's data.");
        WriteInfo(temp, new BackupInfo { Version = old.Version, StartWithWindows = old.StartsWithWindows(), TakenAt = now });

        // The previous backup goes only when the new one is complete.
        var previous = Backup + ".old";
        DeleteFolder(previous);
        if (Directory.Exists(Backup)) JsonSettingsStore.WhenFree(() => Directory.Move(Backup, previous));
        JsonSettingsStore.WhenFree(() => Directory.Move(temp, Backup));
        DeleteFolder(previous);
    }

    private void Apply(BackupInfo info)
    {
        var recent = Path.Combine(folder, RecentName);
        var temp = recent + ".tmp";
        DeleteFolder(temp);
        CopyFolder(Path.Combine(Backup, RecentName), temp);
        if (!SameFiles(Path.Combine(Backup, RecentName), temp)) throw new IOException("The copy of Recent captures does not match.");
        DeleteFolder(recent); // from an interrupted move: until "Moved" is written the new Capta never runs
        JsonSettingsStore.WhenFree(() => Directory.Move(temp, recent));

        var settings = JsonSettingsStore.Read(Path.Combine(Backup, SettingsName));
        JsonSettingsStore.Write(Path.Combine(folder, SettingsName), settings);
        if (!SameSettings(JsonSettingsStore.Read(Path.Combine(folder, SettingsName)), settings)) throw new IOException("The copy of the settings does not match.");
        setStartWithWindows(info.StartWithWindows);
    }

    private bool BackupMatches(IOldCapta old) =>
        ReadInfo(Backup) is { } info && info.StartWithWindows == old.StartsWithWindows()
        && SameSettings(JsonSettingsStore.Read(Path.Combine(Backup, SettingsName)), Supported(old.ReadSettings()))
        && SameFiles(old.RecentFolder, Path.Combine(Backup, RecentName));

    /// <summary>Capta only ever stored switches, numbers and text. Anything else is not Capta's, and is named in the log.</summary>
    private static Dictionary<string, object> Supported(IReadOnlyDictionary<string, object> settings)
    {
        foreach (var (key, value) in settings)
            if (!JsonSettingsStore.CanHold(value)) Log.Info($"Not moved: the setting {key} ({value?.GetType().Name})");
        return settings.Where(s => JsonSettingsStore.CanHold(s.Value)).ToDictionary(s => s.Key, s => s.Value);
    }

    private static bool SameSettings(Dictionary<string, object> a, Dictionary<string, object> b) =>
        a.Count == b.Count && a.All(s => b.TryGetValue(s.Key, out var other) && other.Equals(s.Value));

    /// <summary>Recent has no folders inside it. Files that were only half written (.tmp) are not captures.</summary>
    private static IEnumerable<string> Files(string path) => !Directory.Exists(path) ? []
        : Directory.EnumerateFiles(path).Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Files(from)) CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
    }

    /// <summary>On the disk when this returns, not only in Windows' memory: the old package goes soon after.</summary>
    private static void CopyFile(string from, string to)
    {
        using var source = File.OpenRead(from);
        using var target = File.Create(to);
        source.CopyTo(target);
        target.Flush(flushToDisk: true);
    }

    /// <summary>The same names and the same bytes. A damaged capture is moved as it is.</summary>
    private static bool SameFiles(string a, string b)
    {
        var names = Files(a).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (!names.SequenceEqual(Files(b).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)) return false;
        return names.All(name => File.ReadAllBytes(Path.Combine(a, name!)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(b, name!))));
    }

    private static void DeleteFolder(string path) => JsonSettingsStore.WhenFree(() =>
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    });

    public State? ReadState()
    {
        if (!File.Exists(StatePath)) return null;
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(StatePath), MoveJson.Default.State);
        }
        catch (JsonException ex)
        {
            // Unreadable: touch nothing that is here, and no old Capta either.
            Log.Error("move.json is damaged; nothing is moved or removed", ex);
            return new State { Stage = Stage.Fresh };
        }
    }

    private void WriteState(State state) => JsonSettingsStore.WriteWhole(StatePath, JsonSerializer.Serialize(state, MoveJson.Default.State));

    private static BackupInfo? ReadInfo(string backup)
    {
        try
        {
            return File.Exists(InfoPath(backup)) ? JsonSerializer.Deserialize(File.ReadAllText(InfoPath(backup)), MoveJson.Default.BackupInfo) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteInfo(string backup, BackupInfo info) =>
        JsonSettingsStore.WriteWhole(InfoPath(backup), JsonSerializer.Serialize(info, MoveJson.Default.BackupInfo));
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DataMove.State))]
[JsonSerializable(typeof(DataMove.BackupInfo))]
internal sealed partial class MoveJson : JsonSerializerContext;
