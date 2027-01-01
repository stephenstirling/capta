using Capta.Capture;
using Windows.Graphics;

namespace Capta.Services;

/// <summary>User preferences: in the package's settings store, or in settings.json for the plain program.</summary>
public static class Settings
{
    private static readonly ISettingsStore s_store = AppFolders.IsPackaged
        ? new PackageSettingsStore()
        : new JsonSettingsStore(Path.Combine(AppFolders.Data, "settings.json"));

    /// <summary>Copy each capture to the clipboard as soon as it's taken. On by default.</summary>
    public static bool AutoCopy
    {
        get => Get(nameof(AutoCopy), true);
        set => Set(nameof(AutoCopy), value);
    }

    /// <summary>Cover emails, phone numbers and long digit runs in a capture before it's copied. Off by default.</summary>
    public static bool AutoRedact
    {
        get => Get(nameof(AutoRedact), false);
        set => Set(nameof(AutoRedact), value);
    }

    /// <summary>
    /// Read the text in a capture (on-device OCR) and save it in the PNG's metadata, so image apps can
    /// search it. On by default. Off: no OCR is run for the file and no text is written. This doesn't affect Grab text,
    /// Copy text or Redact personal info, which read the screen's text for their own purposes.
    /// </summary>
    public static bool SaveTextInCaptures
    {
        get => Get(nameof(SaveTextInCaptures), true);
        set => Set(nameof(SaveTextInCaptures), value);
    }

    /// <summary>The last Region selection on the virtual desktop, for "Repeat last region". Null until one is made.</summary>
    public static RectInt32? LastRegion
    {
        get
        {
            var parts = Get<string?>(nameof(LastRegion), null)?.Split(',');
            if (parts is { Length: 4 }
                && int.TryParse(parts[0], out var x) && int.TryParse(parts[1], out var y)
                && int.TryParse(parts[2], out var width) && int.TryParse(parts[3], out var height))
                return new RectInt32(x, y, width, height);
            return null;
        }
        set
        {
            if (value is { } r) Set(nameof(LastRegion), $"{r.X},{r.Y},{r.Width},{r.Height}");
            else Set(nameof(LastRegion), null);
        }
    }

    /// <summary>Auto-copy puts the smaller "Copy for chat" image on the clipboard instead of the full one.</summary>
    public static bool CopyForChat
    {
        get => Get(nameof(CopyForChat), false);
        set => Set(nameof(CopyForChat), value);
    }

    /// <summary>Delay before a toolbar capture starts, in seconds (0 = off).</summary>
    public static int CaptureDelaySeconds
    {
        get => Get(nameof(CaptureDelaySeconds), 0);
        set => Set(nameof(CaptureDelaySeconds), value);
    }

    /// <summary>The mode selected in the toolbar's mode group; New captures in this mode.</summary>
    public static CaptureMode ToolbarMode
    {
        get => (CaptureMode)Get(nameof(ToolbarMode), (int)CaptureMode.Region);
        set => Set(nameof(ToolbarMode), (int)value);
    }

    public static bool ToolbarKeepOnTop
    {
        get => Get(nameof(ToolbarKeepOnTop), true);
        set => Set(nameof(ToolbarKeepOnTop), value);
    }

    /// <summary>Launch without opening a window (Print Screen still works). On by default.</summary>
    public static bool StartQuietly
    {
        get => Get(nameof(StartQuietly), true);
        set => Set(nameof(StartQuietly), value);
    }

    public static bool ShowToolbarAtStartup
    {
        get => Get(nameof(ShowToolbarAtStartup), false);
        set => Set(nameof(ShowToolbarAtStartup), value);
    }

    /// <summary>When off, closing the toolbar (×) exits Capta. Hide to tray always keeps it running.</summary>
    public static bool KeepRunningWhenToolbarClosed
    {
        get => Get(nameof(KeepRunningWhenToolbarClosed), true);
        set => Set(nameof(KeepRunningWhenToolbarClosed), value);
    }

    /// <summary>Set once first-run setup has been completed or closed.</summary>
    public static bool FirstRunDone
    {
        get => Get(nameof(FirstRunDone), false);
        set => Set(nameof(FirstRunDone), value);
    }

    /// <summary>"Start with Windows" was turned on once, on the first run; after that the choice is the user's.</summary>
    public static bool StartupFirstRunHandled
    {
        get => Get("StartupTask.FirstRunHandled", false);
        set => Set("StartupTask.FirstRunHandled", value);
    }

    /// <summary>The Print Screen conflict was explained. The name is the old notice window's, so it isn't shown twice.</summary>
    public static bool PrintScreenExplained
    {
        get => Get("PrintScreenNotice.Shown", false);
        set => Set("PrintScreenNotice.Shown", value);
    }

    /// <summary>The user was told where Windows' screenshot border setting is. Told once.</summary>
    public static bool BorderExplained
    {
        get => Get(nameof(BorderExplained), false);
        set => Set(nameof(BorderExplained), value);
    }

    public static AppTheme Theme
    {
        get => (AppTheme)Get(nameof(Theme), (int)AppTheme.System);
        set => Set(nameof(Theme), (int)value);
    }

    /// <summary>Where captures are saved (Save As starts here). Default: Pictures\Captures.</summary>
    public static string CaptureFolder
    {
        get => Get(nameof(CaptureFolder), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Captures"));
        set => Set(nameof(CaptureFolder), value);
    }


    // ---- Colour & HDR ----

    public static bool MatchWindowsSdrWhite
    {
        get => Get(nameof(MatchWindowsSdrWhite), true);
        set => Set(nameof(MatchWindowsSdrWhite), value);
    }

    /// <summary>SDR white in nits (80 to 480) when not matching Windows.</summary>
    public static double SdrWhiteNits
    {
        get => Get(nameof(SdrWhiteNits), 240.0);
        set => Set(nameof(SdrWhiteNits), value);
    }

    /// <summary>Clip by default: SDR colours stay exact (the original v1 decision).</summary>
    public static HighlightRollOff RollOff
    {
        get => (HighlightRollOff)Get(nameof(RollOff), (int)HighlightRollOff.Clip);
        set => Set(nameof(RollOff), (int)value);
    }

    public static bool EmbedColourProfile
    {
        get => Get(nameof(EmbedColourProfile), true);
        set => Set(nameof(EmbedColourProfile), value);
    }

    public static ColourSpace ColourSpace
    {
        get => (ColourSpace)Get(nameof(ColourSpace), (int)ColourSpace.Srgb);
        set => Set(nameof(ColourSpace), (int)value);
    }

    /// <summary>Off by default: most monitor profiles are vendor defaults, and correcting shifts app colours.</summary>
    public static bool CorrectMonitorProfiles
    {
        get => Get(nameof(CorrectMonitorProfiles), false);
        set => Set(nameof(CorrectMonitorProfiles), value);
    }

    /// <summary>Ask GitHub Releases once a day for a newer Capta (website build only). On by default.</summary>
    public static bool CheckForUpdates
    {
        get => Get(nameof(CheckForUpdates), true);
        set => Set(nameof(CheckForUpdates), value);
    }

    /// <summary>When the last background update check ran.</summary>
    public static DateTimeOffset? LastUpdateCheck
    {
        get => Get<string?>(nameof(LastUpdateCheck), null) is { } s && long.TryParse(s, out var ticks)
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;
        set => Set(nameof(LastUpdateCheck), value?.UtcTicks.ToString());
    }

    /// <summary>The release tag the update card was last shown for, so a background check shows it once.</summary>
    public static string? LastNotifiedUpdate
    {
        get => Get<string?>(nameof(LastNotifiedUpdate), null);
        set => Set(nameof(LastNotifiedUpdate), value);
    }

    /// <summary>Show the mouse cursor in window captures. Off by default.</summary>
    public static bool IncludeCursor
    {
        get => Get(nameof(IncludeCursor), false);
        set => Set(nameof(IncludeCursor), value);
    }

    public static bool RecordSystemAudio
    {
        get => Get(nameof(RecordSystemAudio), true);
        set => Set(nameof(RecordSystemAudio), value);
    }

    public static bool RecordMicrophone
    {
        get => Get(nameof(RecordMicrophone), false);
        set => Set(nameof(RecordMicrophone), value);
    }

    public static HdrHandling HdrHandling
    {
        get => HdrHandlings.FromStored(Get(nameof(HdrHandling), (int)HdrHandling.ToneMap));
        set => Set(nameof(HdrHandling), (int)value);
    }

    /// <summary>Pushes the colour settings to the capture engine.</summary>
    public static void ApplyCaptureOptions() => CaptureOptions.Current = new CaptureOptions
    {
        MatchWindowsSdrWhite = MatchWindowsSdrWhite,
        SdrWhiteNits = (float)SdrWhiteNits,
        RollOff = RollOff,
        EmbedColourProfile = EmbedColourProfile,
        ColourSpace = ColourSpace,
        CorrectMonitorProfiles = CorrectMonitorProfiles,
        IncludeCursor = IncludeCursor,
    };

    // ---- Shortcuts (see Shortcuts) ----

    public static string? GetShortcut(HotkeyAction action) => Get<string?>("Shortcut." + action, null);

    /// <summary>Null clears the override, restoring the default.</summary>
    public static void SetShortcut(HotkeyAction action, string? chord)
    {
        if (chord is null) Set("Shortcut." + action, null);
        else Set("Shortcut." + action, chord);
    }

    private static T Get<T>(string key, T fallback) => s_store.Get(key) is T t ? t : fallback;

    private static void Set(string key, object? value) => s_store.Set(key, value);
}
